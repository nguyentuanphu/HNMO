// <copyright file="WebsiteTestSpeedController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Operations;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>Request payload for updating host-only test-mode speed settings.</summary>
/// <param name="SpeedMultiplier">Multiplier (<c>1</c> to turn off, or <c>2..100</c>).</param>
/// <param name="FastClickToMove">Whether fast click-to-move is enabled.</param>
/// <param name="LoginName">Optional active game account login name; rejected if it belongs to a real player account.</param>
public sealed record TestSpeedUpdateRequest(int SpeedMultiplier, bool FastClickToMove, string? LoginName = null);

/// <summary>
/// Host-only Test-mode speed (<c>x2..x100</c>) and fast click-to-move API (<c>api/website/test-speed</c>).
/// Always enforces Test mode (<c>-demo</c>), host loopback origin, off-by-default semantics, audit logging,
/// and never activates for real player accounts.
/// </summary>
[ApiController]
[Route("api/website/test-speed")]
[RequestSizeLimit(1024)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class WebsiteTestSpeedController(
    ILogger<WebsiteTestSpeedController> logger,
    AdminAuditSettings? auditSettings = null) : ControllerBase
{
    private bool IsTestModeEnabled => (auditSettings?.IsDemo ?? false) || AdminPanelEnvironment.AreTestToolsAvailable;

    /// <summary>Reads test-mode speed status for a host caller and optional account login name.</summary>
    /// <param name="login">Optional game account login name being evaluated.</param>
    /// <returns>Host/test-mode/account eligibility and effective multiplier.</returns>
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    [HttpGet]
    public IActionResult GetStatus([FromQuery] string? login = null)
    {
        if (!HostComputerRequest.IsFromHostComputer(this.HttpContext))
        {
            var blockedIp = this.HttpContext.Connection.RemoteIpAddress?.ToString();
            TestModeSpeedController.Default.EvaluatePlayer(login, blockedIp, logIfBlocked: true);
            logger.LogWarning("Rejected GET /api/website/test-speed from non-host caller {RemoteIp}.", blockedIp);
            return this.StatusCode(StatusCodes.Status403Forbidden, new
            {
                available = false,
                eligible = false,
                speedMultiplier = TestModeSpeedController.OffMultiplier,
                fastClickToMove = false,
                blockReason = "host_only",
            });
        }

        if (!this.IsTestModeEnabled)
        {
            return this.Ok(new
            {
                available = false,
                eligible = false,
                speedMultiplier = TestModeSpeedController.OffMultiplier,
                fastClickToMove = false,
                blockReason = "test_mode_off",
            });
        }

        var snapshot = TestModeSpeedController.Default.GetSnapshot();
        var remoteIp = this.HttpContext.Connection.RemoteIpAddress?.ToString();
        if (string.IsNullOrWhiteSpace(login))
        {
            return this.Ok(new
            {
                available = true,
                eligible = false,
                speedMultiplier = snapshot.SpeedMultiplier,
                fastClickToMove = snapshot.FastClickToMove,
                blockReason = "login_required",
                audit = TestModeSpeedController.Default.GetAuditEntries().Take(20),
            });
        }

        var decision = TestModeSpeedController.Default.EvaluatePlayer(login, remoteIp, logIfBlocked: true);
        return this.Ok(new
        {
            available = true,
            eligible = decision.Allowed,
            speedMultiplier = decision.EffectiveMultiplier,
            fastClickToMove = decision.FastClickToMove,
            blockReason = decision.BlockReason,
            audit = TestModeSpeedController.Default.GetAuditEntries().Take(20),
        });
    }

    /// <summary>Updates test-mode game speed (<c>1</c> or <c>2..100</c>) and fast click-to-move for host test accounts.</summary>
    /// <param name="request">Requested speed multiplier, fast click-to-move flag, and optional login name.</param>
    /// <returns>Updated speed state or 403/400 on policy/validation failure.</returns>
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    [HttpPost]
    public IActionResult Update([FromBody] TestSpeedUpdateRequest request)
    {
        var isHost = HostComputerRequest.IsFromHostComputer(this.HttpContext);
        if (!isHost)
        {
            TestModeSpeedController.Default.TryUpdate(
                request.SpeedMultiplier,
                request.FastClickToMove,
                isHostCaller: false,
                actor: request.LoginName ?? "remote",
                out var error);
            logger.LogWarning("Rejected POST /api/website/test-speed from non-host caller.");
            return this.StatusCode(StatusCodes.Status403Forbidden, new { error = error ?? "host_only" });
        }

        if (!this.IsTestModeEnabled)
        {
            TestModeSpeedController.Default.TryUpdate(
                request.SpeedMultiplier,
                request.FastClickToMove,
                isHostCaller: true,
                actor: request.LoginName ?? "host",
                out var error);
            return this.StatusCode(StatusCodes.Status403Forbidden, new { error = error ?? "test_mode_off" });
        }

        if (!string.IsNullOrWhiteSpace(request.LoginName)
            && !TestModeSpeedController.Default.IsEligibleTestAccount(request.LoginName))
        {
            var blocked = TestModeSpeedController.Default.EvaluatePlayer(
                request.LoginName,
                this.HttpContext.Connection.RemoteIpAddress?.ToString(),
                logIfBlocked: true);
            logger.LogWarning("Blocked test-speed update for non-test account {LoginName}.", request.LoginName);
            return this.StatusCode(StatusCodes.Status403Forbidden, new
            {
                available = true,
                eligible = false,
                speedMultiplier = TestModeSpeedController.OffMultiplier,
                fastClickToMove = false,
                blockReason = blocked.BlockReason ?? "real_account",
                error = "Test-mode speed cannot be used on real player accounts.",
            });
        }

        if (!TestModeSpeedController.Default.TryUpdate(
            request.SpeedMultiplier,
            request.FastClickToMove,
            isHostCaller: true,
            actor: string.IsNullOrWhiteSpace(request.LoginName) ? "host" : request.LoginName.Trim(),
            out var validationError))
        {
            return this.BadRequest(new { error = validationError });
        }

        var snapshot = TestModeSpeedController.Default.GetSnapshot();
        logger.LogInformation(
            "Updated test-mode speed to {Multiplier}x and fastClickToMove={FastClick} (actor={Actor}).",
            snapshot.SpeedMultiplier,
            snapshot.FastClickToMove,
            request.LoginName ?? "host");

        return this.Ok(new
        {
            available = true,
            eligible = !string.IsNullOrWhiteSpace(request.LoginName),
            speedMultiplier = snapshot.SpeedMultiplier,
            fastClickToMove = snapshot.FastClickToMove,
            blockReason = string.IsNullOrWhiteSpace(request.LoginName) ? "login_required" : null,
        });
    }
}
