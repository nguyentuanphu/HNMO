// <copyright file="WebsiteAccountLiveController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.GameLogic.Offline;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>Request payload for live character view read endpoints.</summary>
/// <param name="LoginName">Server-injected account login name.</param>
/// <param name="Password">Server-injected account password (empty for Google sessions).</param>
/// <param name="CharacterName">Target character name owned by <paramref name="LoginName"/>.</param>
/// <param name="Filter">Optional loot filter (<c>all</c>, <c>rare</c>, <c>excellent</c>, <c>ancient</c>, or <c>jewels</c>).</param>
/// <param name="Limit">Optional maximum loot items (1–200).</param>
public sealed record WebsiteLiveQueryRequest(
    string? LoginName,
    string? Password,
    string? CharacterName,
    string? Filter = "all",
    int Limit = 50);

/// <summary>Request payload for safe offline character controls.</summary>
/// <param name="LoginName">Server-injected account login name.</param>
/// <param name="Password">Server-injected account password.</param>
/// <param name="CharacterName">Target character name.</param>
/// <param name="Action">Control action (<c>stop_offlevel</c>, <c>return_to_town</c>, or <c>toggle_pickup</c>).</param>
/// <param name="Confirm">Required <see langword="true"/> for <c>stop_offlevel</c> and <c>return_to_town</c>.</param>
/// <param name="PickupEnabled">Optional explicit pickup override.</param>
public sealed record WebsiteLiveControlRequest(
    string? LoginName,
    string? Password,
    string? CharacterName,
    string? Action,
    bool Confirm = false,
    bool? PickupEnabled = null);

/// <summary>Request payload for account-bound live view Web Push subscriptions.</summary>
/// <param name="LoginName">Server-injected account login name.</param>
/// <param name="Password">Server-injected account password.</param>
/// <param name="CharacterName">Target character name.</param>
/// <param name="Endpoint">Browser push service HTTPS URL.</param>
/// <param name="P256dh">P-256 ECDH key.</param>
/// <param name="Auth">Auth secret.</param>
/// <param name="Language">Alert language (<c>en</c> or <c>vi</c>).</param>
/// <param name="Events">Subset of the 8 <see cref="LiveAlertEventType"/> values.</param>
public sealed record WebsiteLiveAlertRequest(
    string? LoginName,
    string? Password,
    string? CharacterName,
    string? Endpoint,
    string? P256dh = null,
    string? Auth = null,
    string? Language = "en",
    IReadOnlyList<string>? Events = null);

/// <summary>
/// Live character view API (stats, bag artwork, mini-map, loot, 30-day history, safe controls, and push alerts).
/// Requires Hub feature <c>ultimate-autoplay:live-view</c>, server-stamped Google auth (<c>X-HNMO-Auth-Method: google</c>),
/// and host-configurable per-part VIP gating (default tier <c>1</c>; <c>0</c> = free).
/// </summary>
[ApiController]
[Route("api/website/account/live")]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
[RequiresHubFeature("ultimate-autoplay:live-view")]
public sealed class WebsiteAccountLiveController(
    IServerProvider servers,
    ILogger<WebsiteAccountLiveController> logger,
    LiveViewConfigStore? configStore = null,
    LiveAlertSubscriptionStore? alertStore = null,
    LiveDailyHistoryStore? historyStore = null) : ControllerBase
{
    /// <summary>Server-stamped header populated exclusively by the bridge's <c>WebsiteSessions</c> middleware.</summary>
    public const string AuthMethodHeaderName = "X-HNMO-Auth-Method";

    private const int MaxControlActionsPerMinute = 6;
    private static readonly TimeSpan ControlCooldown = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(1);

    private static readonly ConcurrentDictionary<string, ControlRateState> ControlRates = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Gets or sets an optional season key override for deterministic multi-realm unit tests.</summary>
    internal static Func<string>? CurrentSeasonOverrideForTests { get; set; }

    private static string CurrentSeason => CurrentSeasonOverrideForTests?.Invoke() ?? HnmoSeasonInstance.Current;

    private LiveViewConfigStore Configs => configStore ?? LiveViewConfigStore.ForRealm(CurrentSeason);

    private LiveAlertSubscriptionStore Alerts => alertStore ?? LiveAlertSubscriptionStore.ForRealm(CurrentSeason);

    private LiveDailyHistoryStore History => historyStore ?? LiveDailyHistoryStore.ForRealm(CurrentSeason);

    /// <summary>Clears in-memory control rate limits (for deterministic unit tests).</summary>
    internal static void ResetRateLimitsForTests() => ControlRates.Clear();

    /// <summary>Returns live character state and 8x8 bag artwork snapshot.</summary>
    /// <param name="request">Query payload.</param>
    /// <returns>State + bag snapshot, or gated error.</returns>
    [HttpPost("state")]
    public async ValueTask<IActionResult> StateAsync([FromBody] WebsiteLiveQueryRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (this.CheckPreconditions(request.LoginName, request.CharacterName, LiveViewParts.StatsLoot, out var cfg) is { } failure)
        {
            return failure;
        }

        var (reply, serverErr) = await this.FindStateAsync(request.LoginName!, request.CharacterName!, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (serverErr is not null)
        {
            return serverErr;
        }

        if (this.CheckVipGate(reply!.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.StatsLoot)) is { } vipFail)
        {
            return vipFail;
        }

        return this.Ok(new
        {
            realm = reply.State.Realm,
            character = reply.State,
            bag = reply.Bag,
            isAlive = reply.IsAlive,
            vipLevel = reply.VipLevel,
            offline = new { pickupEnabled = reply.State.PickupEnabled },
        });
    }

    /// <summary>Returns 2D mini-map snapshot (excluding invisible GMs).</summary>
    /// <param name="request">Query payload.</param>
    /// <returns>Mini-map JSON snapshot, or gated error.</returns>
    [HttpPost("minimap")]
    public async ValueTask<IActionResult> MinimapAsync([FromBody] WebsiteLiveQueryRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (this.CheckPreconditions(request.LoginName, request.CharacterName, LiveViewParts.Minimap, out var cfg) is { } failure)
        {
            return failure;
        }

        var (reply, serverErr) = await this.FindStateAsync(request.LoginName!, request.CharacterName!, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (serverErr is not null)
        {
            return serverErr;
        }

        if (this.CheckVipGate(reply!.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.Minimap)) is { } vipFail)
        {
            return vipFail;
        }

        foreach (var server in this.LiveServers())
        {
            var snap = await server.GetLiveMinimapAsync(request.LoginName!, request.CharacterName!, this.HttpContext.RequestAborted).ConfigureAwait(false);
            if (snap is not null)
            {
                return this.Ok(snap);
            }
        }

        return this.NotFound(new { error = LiveErrorCodes.CharacterNotFound });
    }

    /// <summary>Returns recent bounded loot entries with artwork metadata.</summary>
    /// <param name="request">Query payload.</param>
    /// <returns>Loot entries, or gated error.</returns>
    [HttpPost("loot")]
    public async ValueTask<IActionResult> LootAsync([FromBody] WebsiteLiveQueryRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (this.CheckPreconditions(request.LoginName, request.CharacterName, LiveViewParts.StatsLoot, out var cfg) is { } failure)
        {
            return failure;
        }

        var (reply, serverErr) = await this.FindStateAsync(request.LoginName!, request.CharacterName!, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (serverErr is not null)
        {
            return serverErr;
        }

        if (this.CheckVipGate(reply!.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.StatsLoot)) is { } vipFail)
        {
            return vipFail;
        }

        var filter = string.IsNullOrWhiteSpace(request.Filter) ? "all" : request.Filter.Trim();
        var limit = Math.Clamp(request.Limit, 1, LiveCharacterSessionTracker.MaxLootEntries);
        foreach (var server in this.LiveServers())
        {
            var entries = await server.GetLiveLootAsync(request.LoginName!, request.CharacterName!, filter, limit, this.HttpContext.RequestAborted).ConfigureAwait(false);
            if (entries is not null)
            {
                return this.Ok(new { filter, items = entries });
            }
        }

        return this.NotFound(new { error = LiveErrorCodes.CharacterNotFound });
    }

    /// <summary>Returns up to 30 Sydney-calendar days of offline farming history for the owned character.</summary>
    /// <param name="request">Query payload.</param>
    /// <returns>Daily history array, or gated error.</returns>
    [HttpPost("history")]
    public async ValueTask<IActionResult> HistoryAsync([FromBody] WebsiteLiveQueryRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (this.CheckPreconditions(request.LoginName, request.CharacterName, LiveViewParts.StatsLoot, out var cfg) is { } failure)
        {
            return failure;
        }

        var (reply, serverErr) = await this.FindStateAsync(request.LoginName!, request.CharacterName!, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (serverErr is not null)
        {
            return serverErr;
        }

        if (this.CheckVipGate(reply!.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.StatsLoot)) is { } vipFail)
        {
            return vipFail;
        }

        var days = this.History.Get(request.LoginName!, request.CharacterName!);
        return this.Ok(new { realm = CurrentSeason, characterName = request.CharacterName, days });
    }

    /// <summary>Executes a safe offline control (<c>stop_offlevel</c>, <c>return_to_town</c>, or <c>toggle_pickup</c>).</summary>
    /// <param name="request">Control payload.</param>
    /// <returns>Control result, or gated/rate-limited error.</returns>
    [HttpPost("control")]
    public async ValueTask<IActionResult> ControlAsync([FromBody] WebsiteLiveControlRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (this.CheckPreconditions(request.LoginName, request.CharacterName, LiveViewParts.Controls, out var cfg) is { } failure)
        {
            return failure;
        }

        var (reply, serverErr) = await this.FindStateAsync(request.LoginName!, request.CharacterName!, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (serverErr is not null)
        {
            return serverErr;
        }

        if (this.CheckVipGate(reply!.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.Controls)) is { } vipFail)
        {
            return vipFail;
        }

        var ip = this.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "local";
        if (CheckControlRateLimit(ip, request.LoginName!, request.CharacterName!, DateTimeOffset.UtcNow, out var retrySeconds))
        {
            return this.StatusCode(StatusCodes.Status429TooManyRequests, new { error = "rate_limited", retryAfterSeconds = retrySeconds });
        }

        var controlReq = new LiveControlRequest(request.Action ?? string.Empty, request.Confirm, request.PickupEnabled);
        LiveControlResult? lastResult = null;
        foreach (var server in this.LiveServers())
        {
            var res = await server.ExecuteLiveControlAsync(request.LoginName!, request.CharacterName!, controlReq, this.HttpContext.RequestAborted).ConfigureAwait(false);
            if (res.ErrorCode == LiveErrorCodes.CharacterNotFound)
            {
                continue;
            }

            lastResult = res;
            break;
        }

        if (lastResult is null)
        {
            return this.NotFound(new { error = LiveErrorCodes.CharacterNotFound });
        }

        if (!lastResult.Accepted)
        {
            return this.StatusCode(lastResult.StatusCode, new { error = lastResult.ErrorCode, message = lastResult.Message });
        }

        logger.LogInformation(
            "Live view control {Action} accepted for {LoginName}/{CharacterName} on {Realm}.",
            controlReq.Action,
            request.LoginName,
            request.CharacterName,
            CurrentSeason);

        return this.Ok(new
        {
            ok = true,
            pickupEnabled = lastResult.PickupEnabled,
            stopped = lastResult.Stopped,
            message = lastResult.Message,
        });
    }

    /// <summary>Returns the caller's own push alert subscriptions.</summary>
    /// <param name="request">Alert request payload.</param>
    /// <returns>Account-bound subscriptions.</returns>
    [HttpPost("alerts/state")]
    public IActionResult AlertsState([FromBody] WebsiteLiveAlertRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (this.CheckPreconditions(request.LoginName, request.CharacterName, LiveViewParts.Push, out _) is { } failure)
        {
            return failure;
        }

        var items = this.Alerts.ListForAccount(request.LoginName!, request.CharacterName);
        return this.Ok(new { subscriptions = items });
    }

    /// <summary>Subscribes an account-bound Web Push endpoint to live character alerts.</summary>
    /// <param name="request">Subscription payload.</param>
    /// <returns>Subscription result.</returns>
    [HttpPost("alerts/subscribe")]
    public async ValueTask<IActionResult> AlertsSubscribeAsync([FromBody] WebsiteLiveAlertRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (this.CheckPreconditions(request.LoginName, request.CharacterName, LiveViewParts.Push, out var cfg) is { } failure)
        {
            return failure;
        }

        var (reply, serverErr) = await this.FindStateAsync(request.LoginName!, request.CharacterName!, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (serverErr is not null)
        {
            return serverErr;
        }

        if (this.CheckVipGate(reply!.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.Push)) is { } vipFail)
        {
            return vipFail;
        }

        var sub = new LiveAlertSubscription(
            request.LoginName!,
            CurrentSeason,
            request.CharacterName!,
            request.Endpoint ?? string.Empty,
            request.P256dh ?? string.Empty,
            request.Auth ?? string.Empty,
            request.Language ?? "en",
            request.Events ?? [],
            DateTimeOffset.UtcNow);

        if (!this.Alerts.TrySubscribe(sub, out var error))
        {
            return this.BadRequest(new { error });
        }

        return this.Ok(new { ok = true });
    }

    /// <summary>Removes an account-bound Web Push subscription.</summary>
    /// <param name="request">Unsubscribe payload.</param>
    /// <returns>Removed count.</returns>
    [HttpPost("alerts/unsubscribe")]
    public IActionResult AlertsUnsubscribe([FromBody] WebsiteLiveAlertRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (this.CheckPreconditions(request.LoginName, request.CharacterName, LiveViewParts.Push, out _) is { } failure)
        {
            return failure;
        }

        var removed = this.Alerts.Unsubscribe(request.LoginName!, request.Endpoint ?? string.Empty, request.CharacterName);
        return this.Ok(new { ok = true, removed });
    }

    private static bool CheckControlRateLimit(string ip, string loginName, string characterName, DateTimeOffset nowUtc, out int retryAfterSeconds)
    {
        var key = $"{ip}:{loginName}:{characterName}";
        var state = ControlRates.GetOrAdd(key, _ => new ControlRateState());
        lock (state.Gate)
        {
            if (state.LastActionUtc is { } last && nowUtc - last < ControlCooldown)
            {
                retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((ControlCooldown - (nowUtc - last)).TotalSeconds));
                return true;
            }

            state.Timestamps.RemoveAll(t => nowUtc - t >= RateWindow);
            if (state.Timestamps.Count >= MaxControlActionsPerMinute)
            {
                var oldest = state.Timestamps[0];
                retryAfterSeconds = Math.Max(1, (int)Math.Ceiling((RateWindow - (nowUtc - oldest)).TotalSeconds));
                return true;
            }

            state.LastActionUtc = nowUtc;
            state.Timestamps.Add(nowUtc);
            retryAfterSeconds = 0;
            return false;
        }
    }

    private IActionResult? CheckPreconditions(string? loginName, string? characterName, string part, out LiveViewConfig config)
    {
        config = this.Configs.Get();
        if (!config.Enabled)
        {
            return this.StatusCode(StatusCodes.Status403Forbidden, new { error = LiveErrorCodes.LiveViewDisabled });
        }

        var authMethod = this.Request.Headers[AuthMethodHeaderName].FirstOrDefault();
        if (!string.Equals(authMethod, "google", StringComparison.OrdinalIgnoreCase))
        {
            return this.StatusCode(StatusCodes.Status403Forbidden, new { error = "google_signin_required" });
        }

        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrWhiteSpace(characterName))
        {
            return this.BadRequest(new { error = LiveErrorCodes.InvalidRequest });
        }

        _ = part;
        return null;
    }

    private IActionResult? CheckVipGate(int currentVipLevel, int requiredVipLevel)
    {
        if (!LiveVipGateRules.IsPartAllowed(currentVipLevel, requiredVipLevel))
        {
            return this.StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = "vip_required",
                requiredVipLevel,
                currentVipLevel,
            });
        }

        return null;
    }

    private IEnumerable<IWebsiteAccountGameServer> LiveServers()
        => servers.Servers.Where(s => s.Type == ServerType.GameServer).OfType<IWebsiteAccountGameServer>();

    private async ValueTask<(LiveCharacterStateReply? Reply, IActionResult? Error)> FindStateAsync(string loginName, string characterName, CancellationToken cancellationToken)
    {
        foreach (var server in this.LiveServers())
        {
            var reply = await server.GetLiveCharacterStateAsync(loginName, characterName, CurrentSeason, cancellationToken).ConfigureAwait(false);
            if (reply is not null)
            {
                return (reply, null);
            }
        }

        return (null, this.NotFound(new { error = LiveErrorCodes.CharacterNotFound }));
    }

    private sealed class ControlRateState
    {
        public object Gate { get; } = new();

        public DateTimeOffset? LastActionUtc { get; set; }

        public List<DateTimeOffset> Timestamps { get; } = [];
    }
}
