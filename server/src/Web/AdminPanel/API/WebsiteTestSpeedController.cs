// <copyright file="WebsiteTestSpeedController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.Interfaces;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>A change of the test speed.</summary>
/// <param name="SpeedMultiplier">Multiplier (<c>1</c> to turn off, or <c>2..100</c>).</param>
/// <param name="FastClickToMove">Whether fast click-to-move is enabled.</param>
/// <param name="LoginName">The account the caller plays with.</param>
public sealed record TestSpeedUpdateRequest(int SpeedMultiplier, bool FastClickToMove, string? LoginName = null);

/// <summary>
/// The test speed and fast click-to-move for the game's settings window (<c>api/website/test-speed</c>, i230).
/// </summary>
/// <remarks>
/// The web bridge only asks here for the host's own browser. That and the login name are claims: this server lets nobody
/// read or change the speed whose account isn't a test account that is playing here, now, on the host computer, by the
/// address the game connection itself came with.
/// Test mode keeps its data in memory and so has no website keys: like the admin panel, it is open there
/// (<see cref="AdminPolicies.Operator"/>). Every other server asks for the key of the website as always.
/// </remarks>
[ApiController]
[Route("api/website/test-speed")]
[RequestSizeLimit(1024)]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.Operator)]
public sealed class WebsiteTestSpeedController(
    ILogger<WebsiteTestSpeedController> logger,
    IServerProvider? serverProvider = null) : ControllerBase
{
    /// <summary>Reads the test speed a player has now. Reading never writes to the activity log.</summary>
    /// <param name="login">The account the caller plays with.</param>
    /// <returns>Whether the speed-up is available for the account, and the speed that applies now.</returns>
    [HttpGet]
    public async Task<IActionResult> GetStatusAsync([FromQuery] string? login = null)
    {
        if (!this.IsHostCaller())
        {
            return this.Blocked("host_only", available: false);
        }

        if (!TestModeSpeedController.Default.IsTestModeEnabled)
        {
            return this.Ok(State(false, null, "test_mode_off"));
        }

        if (await this.FindPlayerAsync(login).ConfigureAwait(false) is not { } player)
        {
            return this.Ok(State(true, null, "not_playing"));
        }

        var decision = TestModeGameSpeed.Evaluate(player);
        return this.Ok(State(true, decision, decision.BlockReason));
    }

    /// <summary>Changes the test speed (<c>1</c> = off, or <c>2..100</c>) and fast click-to-move.</summary>
    /// <param name="request">The wanted speed and the account the caller plays with.</param>
    /// <returns>The new state, 403 when the caller may not change it, 400 for a wrong value.</returns>
    [HttpPost]
    public async Task<IActionResult> UpdateAsync([FromBody] TestSpeedUpdateRequest request)
    {
        var controller = TestModeSpeedController.Default;
        var actor = string.IsNullOrWhiteSpace(request.LoginName) ? "(none)" : request.LoginName.Trim();
        var isHostCaller = this.IsHostCaller();
        if (!isHostCaller || !controller.IsTestModeEnabled)
        {
            controller.TryUpdate(request.SpeedMultiplier, request.FastClickToMove, isHostCaller, actor, out _);
            logger.LogWarning("Refused a test speed change: {Reason}.", isHostCaller ? "Test mode is off" : "not from the host computer");
            return this.Blocked(isHostCaller ? "test_mode_off" : "host_only", available: false);
        }

        if (await this.FindPlayerAsync(request.LoginName).ConfigureAwait(false) is not { } player)
        {
            logger.LogWarning("Refused a test speed change: the account isn't playing here.");
            return this.Blocked("not_playing", available: true);
        }

        var decision = TestModeGameSpeed.Evaluate(player, logIfBlocked: true);
        if (!decision.Allowed)
        {
            logger.LogWarning("Refused a test speed change: {Reason}.", decision.BlockReason);
            return this.Blocked(decision.BlockReason ?? "real_account", available: true);
        }

        if (!controller.TryUpdate(request.SpeedMultiplier, request.FastClickToMove, isHostCaller: true, actor, out var error))
        {
            return this.BadRequest(new { error });
        }

        decision = TestModeGameSpeed.Evaluate(player);
        return this.Ok(State(true, decision, decision.BlockReason));
    }

    private static object State(bool available, PlayerTestSpeedDecision? decision, string? blockReason) => new
    {
        available,
        eligible = decision?.Allowed ?? false,
        speedMultiplier = decision?.EffectiveMultiplier ?? TestModeSpeedController.OffMultiplier,
        chosenMultiplier = decision?.Allowed is true ? TestModeSpeedController.Default.GetSnapshot().SpeedMultiplier : TestModeSpeedController.OffMultiplier,
        fastClickToMove = decision?.FastClickToMove ?? false,
        blockReason,
    };

    private bool IsHostCaller() => HostComputerRequest.IsFromHostComputer(this.HttpContext) && !WebsitePrefixMiddleware.IsThroughWebsite(this.Request);

    private ObjectResult Blocked(string reason, bool available) => this.StatusCode(StatusCodes.Status403Forbidden, State(available, null, reason));

    private async ValueTask<Player?> FindPlayerAsync(string? login)
    {
        if (string.IsNullOrWhiteSpace(login))
        {
            return null;
        }

        var contexts = (serverProvider?.Servers ?? []).OfType<IGameServerContextProvider>().Select(s => s.Context).Concat(AccountSafetyPlugIn.KnownContexts());
        return await AccountSafetyPlugIn.FindPlayerAsync(contexts, login.Trim()).ConfigureAwait(false);
    }
}
