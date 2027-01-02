// <copyright file="LiveEvents3dController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.GameServer;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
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
    /// <returns>Active public room list (without host-only KB/s or MB numbers).</returns>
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

        return this.Ok(hub.GetPublicRooms(realm));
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

    /// <summary>Streams read-only 3D live event frames using the exact 5-byte header format as <c>WebsiteAccountLiveController</c>.</summary>
    /// <param name="realm">The realm key (<c>s6</c>, <c>s9</c>, <c>arena</c>, <c>classic</c>).</param>
    /// <param name="roomId">The active room ID.</param>
    /// <returns>Framed binary/JSON stream or refusal status code.</returns>
    [HttpGet("stream")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public async Task StreamAsync([FromQuery] string realm, [FromQuery] string roomId)
    {
        this.Response.Headers.CacheControl = "no-store";

        // Never trust X-HNMO-Player-Login unless the caller itself is authenticated (bridge API key or AdminPanel operator).
        if (this.User?.Identity?.IsAuthenticated != true)
        {
            this.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await this.Response.WriteAsJsonAsync(new { error = "unauthorized" }, this.HttpContext.RequestAborted).ConfigureAwait(false);
            return;
        }

        var isApiKeyClient = this.User.HasClaim(c => c.Type == "hnmo:api-client-id")
            || string.Equals(this.User.Identity.AuthenticationType, "HNMO.ApiKey", StringComparison.OrdinalIgnoreCase);
        var hasPlayerSession = !isApiKeyClient
            || !string.IsNullOrWhiteSpace(this.Request.Headers["X-HNMO-Player-Login"].FirstOrDefault());

        var isLinked = HNMO.GameLogic.HubFeatureGate.Default.IsFeatureAllowed("ultimate-autoplay:live-view");
        var join = EventSpectatorFanoutHub.Default.Join(realm ?? string.Empty, roomId ?? string.Empty, isAuthenticated: hasPlayerSession, isHostLinked: isLinked);
        if (!join.Accepted || join.Subscription is null)
        {
            this.Response.StatusCode = join.ErrorCode switch
            {
                "feature_disabled" => 403,
                "unauthorized" => 401,
                "cap_reached" => 429,
                _ => 404,
            };
            await this.Response.WriteAsJsonAsync(new { error = join.ErrorCode ?? "room_not_found" }, this.HttpContext.RequestAborted).ConfigureAwait(false);
            return;
        }

        using var sub = join.Subscription;
        this.Response.StatusCode = 200;
        this.Response.ContentType = "application/octet-stream";
        var header = new byte[5];
        try
        {
            await foreach (var frame in sub.ReadAllAsync(this.HttpContext.RequestAborted).ConfigureAwait(false))
            {
                header[0] = (byte)frame.Kind;
                System.Buffers.Binary.BinaryPrimitives.WriteInt32BigEndian(header.AsSpan(1), frame.Data.Length);
                await this.Response.Body.WriteAsync(header, this.HttpContext.RequestAborted).ConfigureAwait(false);
                await this.Response.Body.WriteAsync(frame.Data, this.HttpContext.RequestAborted).ConfigureAwait(false);
                await this.Response.Body.FlushAsync(this.HttpContext.RequestAborted).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Viewer disconnected.
        }
    }
}
