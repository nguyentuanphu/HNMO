// <copyright file="WebsiteAccountLiveController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Pipelines;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.LiveView;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Hosting;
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

/// <summary>Request payload for the next update of the live view.</summary>
/// <param name="LoginName">Server-injected account login name.</param>
/// <param name="CharacterName">Target character name.</param>
/// <param name="SessionId">The session of the last update, or <see langword="null"/> at the start.</param>
/// <param name="LootAfter">The number of the last known loot entry.</param>
/// <param name="AlertsAfter">The number of the last known alert.</param>
/// <param name="Password">Optional server-injected password when authenticated with password login.</param>
public sealed record WebsiteLiveUpdateRequest(
    string? LoginName,
    string? CharacterName,
    string? SessionId = null,
    long LootAfter = 0,
    long AlertsAfter = 0,
    string? Password = null);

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
/// <param name="Events">Subset of the <see cref="LiveAlertEventType"/> values.</param>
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
/// Requires Hub feature <c>ultimate-autoplay:live-view</c>, server-stamped website auth (<c>X-HNMO-Auth-Method: google</c> or <c>password</c>),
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
    LiveDailyHistoryStore? historyStore = null,
    IPersistenceContextProvider? persistence = null,
    IDataSource<GameConfiguration>? configurations = null,
    ISharedPersistenceContextProvider? sharedPersistence = null) : ControllerBase
{
    /// <summary>Server-stamped header populated exclusively by the bridge's <c>WebsiteSessions</c> middleware.</summary>
    public const string AuthMethodHeaderName = "X-HNMO-Auth-Method";

    /// <summary>Server-stamped opaque session identifier header populated exclusively by the bridge's <c>WebsiteSessions</c> middleware.</summary>
    public const string SessionIdHeaderName = "X-HNMO-Session-Id";

    private const int MaxControlActionsPerMinute = 6;
    private const int MaxControlRateEntries = 10_000;
    private const int RatePruneThreshold = 512;
    private const int MaxAuthCacheEntries = 4096;
    private static readonly TimeSpan AuthCheckTtl = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan ControlCooldown = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan RateWindow = TimeSpan.FromMinutes(1);
    private static readonly byte[] AuthCheckHmacKey = RandomNumberGenerator.GetBytes(32);
    private static readonly HashSet<string> AllowedLootFilters = new(StringComparer.OrdinalIgnoreCase)
    {
        "all",
        "rare",
        "excellent",
        "ancient",
        "jewels",
    };

    private static readonly HashSet<string> AllowedControlActions = new(StringComparer.OrdinalIgnoreCase)
    {
        "stop_offlevel",
        "return_to_town",
        "toggle_pickup",
    };

    private static readonly ConcurrentDictionary<ControlRateKey, ControlRateState> ControlRates = new(ControlRateKeyComparer.Instance);
    private static readonly object AuthCacheGate = new();
    private static readonly Dictionary<AuthCheckKey, AuthCheckEntry> AuthChecks = new();
    private static long _authCheckSequence;

    /// <summary>Gets or sets an optional season key override for deterministic multi-realm unit tests.</summary>
    internal static Func<string>? CurrentSeasonOverrideForTests { get; set; }

    /// <summary>Gets or sets an optional clock for deterministic auth-cache TTL unit tests.</summary>
    internal static TimeProvider AuthClockForTests { get; set; } = TimeProvider.System;

    private static string CurrentSeason => CurrentSeasonOverrideForTests?.Invoke() ?? HnmoSeasonInstance.Current;

    private LiveViewConfigStore Configs => configStore ?? LiveViewConfigStore.ForRealm(CurrentSeason);

    private LiveAlertSubscriptionStore Alerts => alertStore ?? LiveAlertSubscriptionStore.ForRealm(CurrentSeason);

    private LiveDailyHistoryStore History => historyStore ?? LiveDailyHistoryStore.ForRealm(CurrentSeason);

    /// <summary>Clears in-memory control rate limits (for deterministic unit tests).</summary>
    internal static void ResetRateLimitsForTests() => ControlRates.Clear();

    /// <summary>Clears the in-memory live auth check cache (for deterministic unit tests).</summary>
    internal static void ResetAuthCacheForTests()
    {
        lock (AuthCacheGate)
        {
            AuthChecks.Clear();
            _authCheckSequence = 0;
        }
    }

    /// <summary>Gets the current number of cached auth checks (for bounded-capacity unit tests).</summary>
    internal static int AuthCacheCountForTests
    {
        get
        {
            lock (AuthCacheGate)
            {
                return AuthChecks.Count;
            }
        }
    }

    /// <summary>Returns live character state and 8x8 bag artwork snapshot.</summary>
    /// <param name="request">Query payload.</param>
    /// <returns>State + bag snapshot, or gated error.</returns>
    [HttpPost("state")]
    public async ValueTask<IActionResult> StateAsync([FromBody] WebsiteLiveQueryRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        var (cfg, authErr) = await this.AuthorizeLiveAsync(
            request.LoginName,
            request.Password,
            request.CharacterName,
            LiveViewParts.StatsLoot,
            this.HttpContext.RequestAborted,
            storeAuthCheck: true).ConfigureAwait(false);
        if (authErr is not null)
        {
            return authErr;
        }

        var loginName = request.LoginName!.Trim();
        var characterName = request.CharacterName!.Trim();
        var (reply, _, serverErr) = await this.FindStateAsync(loginName, characterName, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (serverErr is not null)
        {
            return serverErr;
        }

        if (this.CheckVipGate(reply!.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.StatsLoot)) is { } vipFail)
        {
            return vipFail;
        }

        return this.Ok(DescribeState(reply));
    }

    /// <summary>Returns everything that may have changed since the last update, limited to the parts which the VIP tier allows.</summary>
    /// <param name="request">The request with the numbers of the last update.</param>
    /// <returns>The state, the mini-map and the news; or gated error.</returns>
    [HttpPost("update")]
    public async ValueTask<IActionResult> UpdateAsync([FromBody] WebsiteLiveUpdateRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        var cancellationToken = this.HttpContext.RequestAborted;
        var (cfg, authErr) = await this.AuthorizeLiveAsync(
            request.LoginName,
            request.Password,
            request.CharacterName,
            LiveViewParts.StatsLoot,
            cancellationToken,
            allowCachedAuth: true,
            storeAuthCheck: true).ConfigureAwait(false);
        if (authErr is not null)
        {
            return authErr;
        }

        var loginName = request.LoginName!.Trim();
        var characterName = request.CharacterName!.Trim();
        var (reply, server, serverErr) = await this.FindStateAsync(loginName, characterName, cancellationToken).ConfigureAwait(false);
        if (serverErr is not null)
        {
            return serverErr;
        }

        var mayHaveState = LiveVipGateRules.IsPartAllowed(reply!.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.StatsLoot));
        var mayHaveMap = LiveVipGateRules.IsPartAllowed(reply.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.Minimap));
        if (!mayHaveState && !mayHaveMap)
        {
            return this.CheckVipGate(reply.VipLevel, Math.Min(cfg.RequiredVipTierFor(LiveViewParts.StatsLoot), cfg.RequiredVipTierFor(LiveViewParts.Minimap)))!;
        }

        return this.Ok(new
        {
            state = mayHaveState ? DescribeState(reply) : null,
            minimap = mayHaveMap ? await server!.GetLiveMinimapAsync(loginName, characterName, cancellationToken).ConfigureAwait(false) : null,
            news = mayHaveState ? await server!.GetLiveNewsAsync(loginName, characterName, request.SessionId, request.LootAfter, request.AlertsAfter, cancellationToken).ConfigureAwait(false) : null,
        });
    }

    /// <summary>Returns 2D mini-map snapshot (excluding invisible GMs).</summary>
    /// <param name="request">Query payload.</param>
    /// <returns>Mini-map JSON snapshot, or gated error.</returns>
    [HttpPost("minimap")]
    public async ValueTask<IActionResult> MinimapAsync([FromBody] WebsiteLiveQueryRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        var (cfg, authErr) = await this.AuthorizeLiveAsync(request.LoginName, request.Password, request.CharacterName, LiveViewParts.Minimap, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (authErr is not null)
        {
            return authErr;
        }

        var loginName = request.LoginName!.Trim();
        var characterName = request.CharacterName!.Trim();
        var (reply, server, serverErr) = await this.FindStateAsync(loginName, characterName, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (serverErr is not null)
        {
            return serverErr;
        }

        if (this.CheckVipGate(reply!.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.Minimap)) is { } vipFail)
        {
            return vipFail;
        }

        var snap = await server!.GetLiveMinimapAsync(loginName, characterName, this.HttpContext.RequestAborted).ConfigureAwait(false);
        return snap is not null
            ? this.Ok(snap)
            : this.NotFound(new { error = LiveErrorCodes.CharacterNotFound });
    }

    /// <summary>Returns recent bounded loot entries with artwork metadata.</summary>
    /// <param name="request">Query payload.</param>
    /// <returns>Loot entries, or gated error.</returns>
    [HttpPost("loot")]
    public async ValueTask<IActionResult> LootAsync([FromBody] WebsiteLiveQueryRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        var (cfg, authErr) = await this.AuthorizeLiveAsync(request.LoginName, request.Password, request.CharacterName, LiveViewParts.StatsLoot, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (authErr is not null)
        {
            return authErr;
        }

        var filter = string.IsNullOrWhiteSpace(request.Filter) ? "all" : request.Filter.Trim().ToLowerInvariant();
        if (!AllowedLootFilters.Contains(filter))
        {
            return this.BadRequest(new { error = LiveErrorCodes.InvalidRequest });
        }

        var loginName = request.LoginName!.Trim();
        var characterName = request.CharacterName!.Trim();
        var (reply, server, serverErr) = await this.FindStateAsync(loginName, characterName, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (serverErr is not null)
        {
            return serverErr;
        }

        if (this.CheckVipGate(reply!.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.StatsLoot)) is { } vipFail)
        {
            return vipFail;
        }

        var limit = Math.Clamp(request.Limit, 1, LiveCharacterSessionTracker.MaxLootEntries);
        var entries = await server!.GetLiveLootAsync(loginName, characterName, filter, limit, this.HttpContext.RequestAborted).ConfigureAwait(false);
        return entries is not null
            ? this.Ok(new { filter, items = entries })
            : this.NotFound(new { error = LiveErrorCodes.CharacterNotFound });
    }

    /// <summary>Returns up to 30 Sydney-calendar days of offline farming history for the owned character.</summary>
    /// <param name="request">Query payload.</param>
    /// <returns>Daily history array, or gated error.</returns>
    [HttpPost("history")]
    public async ValueTask<IActionResult> HistoryAsync([FromBody] WebsiteLiveQueryRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        var (cfg, authErr) = await this.AuthorizeLiveAsync(request.LoginName, request.Password, request.CharacterName, LiveViewParts.StatsLoot, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (authErr is not null)
        {
            return authErr;
        }

        var loginName = request.LoginName!.Trim();
        var characterName = request.CharacterName!.Trim();
        var requiredTier = cfg.RequiredVipTierFor(LiveViewParts.StatsLoot);
        var (vipLevel, ownerErr) = await this.ResolveOwnershipAndVipAsync(loginName, characterName, requiredTier, allowPersisted: true, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (ownerErr is not null)
        {
            return ownerErr;
        }

        if (this.CheckVipGate(vipLevel, requiredTier) is { } vipFail)
        {
            return vipFail;
        }

        var days = this.History.Get(loginName, characterName);
        return this.Ok(new { realm = CurrentSeason, characterName, days });
    }

    /// <summary>Authorizes a read-only 3D watch-live spectator session against ownership, ban, enabled, VIP tier, and capacity rules without consuming a slot.</summary>
    /// <param name="request">Query payload.</param>
    /// <returns>Authorization confirmation or gated error.</returns>
    [HttpPost("spectate/authorize")]
    public async ValueTask<IActionResult> SpectateAuthorizeAsync([FromBody] WebsiteLiveQueryRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        var (cfg, authErr) = await this.AuthorizeLiveAsync(request.LoginName, request.Password, request.CharacterName, LiveViewParts.WatchLive, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (authErr is not null)
        {
            return authErr;
        }

        var loginName = request.LoginName!.Trim();
        var characterName = request.CharacterName!.Trim();
        var (reply, server, serverErr) = await this.FindStateAsync(loginName, characterName, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (serverErr is not null)
        {
            return serverErr;
        }

        if (this.CheckVipGate(reply!.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.WatchLive)) is { } vipFail)
        {
            return vipFail;
        }

        if (server!.CheckLiveSpectatorCapacity(loginName, characterName, CurrentSeason) is { } capacityError)
        {
            return MapSpectatorError(capacityError);
        }

        return this.Ok(new
        {
            ok = true,
            realm = reply.State.Realm,
            characterName = reply.State.CharacterName,
            vipLevel = reply.VipLevel,
        });
    }

    /// <summary>
    /// Streams what the game would show at the place of the character. Each frame is one byte for its kind
    /// (<see cref="LiveSpectatorFrameKind"/>), four bytes for its length (big endian) and the data.
    /// </summary>
    /// <param name="request">Query payload.</param>
    /// <returns>Nothing after the stream, or gated error.</returns>
    [HttpPost("spectate")]
    public async ValueTask<IActionResult> SpectateAsync([FromBody] WebsiteLiveQueryRequest request)
    {
        if (await this.SpectateAuthorizeAsync(request).ConfigureAwait(false) is var allowed and not OkObjectResult)
        {
            return allowed;
        }

        // An open view would hold up the end of the program until the web server gives up waiting for it.
        var stopping = (this.HttpContext.RequestServices?.GetService(typeof(IHostApplicationLifetime)) as IHostApplicationLifetime)?.ApplicationStopping ?? CancellationToken.None;
        using var ending = CancellationTokenSource.CreateLinkedTokenSource(this.HttpContext.RequestAborted, stopping);
        var cancellationToken = ending.Token;
        var loginName = request.LoginName!.Trim();
        var characterName = request.CharacterName!.Trim();
        var (_, server, serverErr) = await this.FindStateAsync(loginName, characterName, cancellationToken).ConfigureAwait(false);
        if (serverErr is not null)
        {
            return serverErr;
        }

        var opened = await server!.OpenLiveSpectatorAsync(loginName, characterName, CurrentSeason, cancellationToken).ConfigureAwait(false);
        if (opened.Stream is not { } stream)
        {
            return MapSpectatorError(opened.ErrorCode ?? LiveErrorCodes.SpectatorStreamUnavailable);
        }

        await using (stream.ConfigureAwait(false))
        {
            this.Response.ContentType = "application/octet-stream";
            this.HttpContext.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();
            try
            {
                await WriteFramesAsync(stream, this.Response.BodyWriter, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is OperationCanceledException or IOException)
            {
                // The viewer is gone, or the program ends. Then the cut connection tells the website that it isn't the normal end of the view.
                if (stopping.IsCancellationRequested)
                {
                    this.HttpContext.Abort();
                }
            }
        }

        return new EmptyResult();
    }

    /// <summary>Executes a safe offline control (<c>stop_offlevel</c>, <c>return_to_town</c>, or <c>toggle_pickup</c>).</summary>
    /// <param name="request">Control payload.</param>
    /// <returns>Control result, or gated/rate-limited error.</returns>
    [HttpPost("control")]
    public async ValueTask<IActionResult> ControlAsync([FromBody] WebsiteLiveControlRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        var (cfg, authErr) = await this.AuthorizeLiveAsync(request.LoginName, request.Password, request.CharacterName, LiveViewParts.Controls, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (authErr is not null)
        {
            return authErr;
        }

        var loginName = request.LoginName!.Trim();
        var characterName = request.CharacterName!.Trim();
        var action = request.Action?.Trim().ToLowerInvariant() ?? string.Empty;
        var safeAction = SanitizeActionForLog(request.Action);
        if (!AllowedControlActions.Contains(action))
        {
            logger.LogWarning("Live view control {Action} rejected (invalid_request) for {LoginName}/{CharacterName} on {Realm}.", safeAction, loginName, characterName, CurrentSeason);
            return this.BadRequest(new { error = LiveErrorCodes.InvalidRequest });
        }

        if (action is "stop_offlevel" or "return_to_town" && !request.Confirm)
        {
            logger.LogWarning("Live view control {Action} rejected (confirm_required) for {LoginName}/{CharacterName} on {Realm}.", safeAction, loginName, characterName, CurrentSeason);
            return this.BadRequest(new { error = LiveErrorCodes.ConfirmRequired, message = "Confirmation (confirm: true) is required." });
        }

        var (reply, server, serverErr) = await this.FindStateAsync(loginName, characterName, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (serverErr is not null)
        {
            logger.LogWarning("Live view control {Action} rejected (character_not_found) for {LoginName}/{CharacterName} on {Realm}.", safeAction, loginName, characterName, CurrentSeason);
            return serverErr;
        }

        if (this.CheckVipGate(reply!.VipLevel, cfg.RequiredVipTierFor(LiveViewParts.Controls)) is { } vipFail)
        {
            logger.LogWarning("Live view control {Action} rejected (vip_tier_required) for {LoginName}/{CharacterName} on {Realm}.", safeAction, loginName, characterName, CurrentSeason);
            return vipFail;
        }

        var ip = this.HttpContext.Connection.RemoteIpAddress?.ToString() ?? "local";
        if (CheckControlRateLimit(ip, loginName, characterName, DateTimeOffset.UtcNow, out var retrySeconds))
        {
            logger.LogWarning("Live view control {Action} rejected (rate_limited) for {LoginName}/{CharacterName} on {Realm}.", safeAction, loginName, characterName, CurrentSeason);
            return this.StatusCode(StatusCodes.Status429TooManyRequests, new { error = LiveErrorCodes.RateLimited, retryAfterSeconds = retrySeconds });
        }

        var controlReq = new LiveControlRequest(action, request.Confirm, request.PickupEnabled);
        var lastResult = await server!.ExecuteLiveControlAsync(loginName, characterName, controlReq, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (!lastResult.Accepted)
        {
            logger.LogWarning("Live view control {Action} rejected ({ErrorCode}) for {LoginName}/{CharacterName} on {Realm}.", safeAction, lastResult.ErrorCode, loginName, characterName, CurrentSeason);
            return this.StatusCode(lastResult.StatusCode, new { error = lastResult.ErrorCode, message = lastResult.Message });
        }

        logger.LogInformation(
            "Live view control {Action} accepted for {LoginName}/{CharacterName} on {Realm}.",
            safeAction,
            loginName,
            characterName,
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
    public async ValueTask<IActionResult> AlertsStateAsync([FromBody] WebsiteLiveAlertRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        var cancellationToken = this.HttpContext.RequestAborted;
        var (cfg, authErr) = await this.AuthorizeLiveAsync(request.LoginName, request.Password, request.CharacterName, LiveViewParts.Push, cancellationToken, requireCharacterName: false).ConfigureAwait(false);
        if (authErr is not null)
        {
            return authErr;
        }

        var loginName = request.LoginName!.Trim();
        var characterName = string.IsNullOrWhiteSpace(request.CharacterName) ? null : request.CharacterName.Trim();
        var requiredTier = cfg.RequiredVipTierFor(LiveViewParts.Push);
        int vipLevel;
        if (characterName is not null)
        {
            var (resolvedVip, ownerErr) = await this.ResolveOwnershipAndVipAsync(loginName, characterName, requiredTier, allowPersisted: true, cancellationToken).ConfigureAwait(false);
            if (ownerErr is not null)
            {
                return ownerErr;
            }

            vipLevel = resolvedVip;
        }
        else
        {
            vipLevel = await this.ResolveAccountVipLevelAsync(loginName, requiredTier, cancellationToken).ConfigureAwait(false);
        }

        if (this.CheckVipGate(vipLevel, requiredTier) is { } vipFail)
        {
            return vipFail;
        }

        var items = this.Alerts.ListForAccount(loginName, characterName);
        var publicKey = this.LiveServers().Select(server => server.GetLivePushPublicKey()).FirstOrDefault(key => !string.IsNullOrEmpty(key));
        return this.Ok(new { subscriptions = items, vapidPublicKey = publicKey });
    }

    /// <summary>Subscribes an account-bound Web Push endpoint to live character alerts.</summary>
    /// <param name="request">Subscription payload.</param>
    /// <returns>Subscription result.</returns>
    [HttpPost("alerts/subscribe")]
    public async ValueTask<IActionResult> AlertsSubscribeAsync([FromBody] WebsiteLiveAlertRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        var (cfg, authErr) = await this.AuthorizeLiveAsync(request.LoginName, request.Password, request.CharacterName, LiveViewParts.Push, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (authErr is not null)
        {
            return authErr;
        }

        var loginName = request.LoginName!.Trim();
        var characterName = request.CharacterName!.Trim();
        var requiredTier = cfg.RequiredVipTierFor(LiveViewParts.Push);
        var (vipLevel, ownerErr) = await this.ResolveOwnershipAndVipAsync(loginName, characterName, requiredTier, allowPersisted: true, this.HttpContext.RequestAborted).ConfigureAwait(false);
        if (ownerErr is not null)
        {
            return ownerErr;
        }

        if (this.CheckVipGate(vipLevel, requiredTier) is { } vipFail)
        {
            return vipFail;
        }

        var sub = new LiveAlertSubscription(
            loginName,
            CurrentSeason,
            characterName,
            request.Endpoint ?? string.Empty,
            request.P256dh ?? string.Empty,
            request.Auth ?? string.Empty,
            request.Language ?? "en",
            request.Events ?? [],
            DateTimeOffset.UtcNow);

        if (!this.Alerts.TrySubscribe(sub, out var error))
        {
            return error == LiveErrorCodes.SubscriptionLimitReached
                ? this.StatusCode(StatusCodes.Status429TooManyRequests, new { error })
                : error == LiveErrorCodes.FeatureNotLicensed
                    ? this.StatusCode(StatusCodes.Status403Forbidden, new { error })
                    : this.BadRequest(new { error });
        }

        return this.Ok(new { ok = true });
    }

    /// <summary>Removes an account-bound Web Push subscription (character name optional).</summary>
    /// <param name="request">Unsubscribe payload.</param>
    /// <returns>Removed count.</returns>
    [HttpPost("alerts/unsubscribe")]
    public async ValueTask<IActionResult> AlertsUnsubscribeAsync([FromBody] WebsiteLiveAlertRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        var cancellationToken = this.HttpContext.RequestAborted;
        var (_, authErr) = await this.AuthorizeLiveAsync(request.LoginName, request.Password, request.CharacterName, LiveViewParts.Push, cancellationToken, requireCharacterName: false).ConfigureAwait(false);
        if (authErr is not null)
        {
            return authErr;
        }

        var loginName = request.LoginName!.Trim();
        var characterName = string.IsNullOrWhiteSpace(request.CharacterName) ? null : request.CharacterName.Trim();
        if (characterName is not null)
        {
            var (_, ownerErr) = await this.ResolveOwnershipAndVipAsync(loginName, characterName, 0, allowPersisted: true, cancellationToken).ConfigureAwait(false);
            if (ownerErr is not null)
            {
                return ownerErr;
            }
        }

        var removed = this.Alerts.Unsubscribe(loginName, request.Endpoint ?? string.Empty, characterName);
        return this.Ok(new { ok = true, removed });
    }

    private static object DescribeState(LiveCharacterStateReply reply) => new
    {
        realm = reply.State.Realm,
        character = reply.State,
        bag = reply.Bag,
        isAlive = reply.IsAlive,
        vipLevel = reply.VipLevel,
        offline = new { pickupEnabled = reply.State.PickupEnabled },
    };

    private static async ValueTask WriteFramesAsync(ILiveSpectatorStream stream, PipeWriter output, CancellationToken cancellationToken)
    {
        await using var frames = stream.ReadAllAsync(cancellationToken).GetAsyncEnumerator(cancellationToken);
        while (true)
        {
            var next = frames.MoveNextAsync();
            if (!next.IsCompleted)
            {
                // Nothing more waits: what is written goes out now, so that packets which belong together travel together.
                await output.FlushAsync(cancellationToken).ConfigureAwait(false);
            }

            if (!await next.ConfigureAwait(false))
            {
                break;
            }

            var frame = frames.Current;
            WriteHeader(output, frame);
            await output.WriteAsync(frame.Data, cancellationToken).ConfigureAwait(false);
        }

        await output.FlushAsync(cancellationToken).ConfigureAwait(false);

        static void WriteHeader(PipeWriter output, LiveSpectatorFrame frame)
        {
            var header = output.GetSpan(5);
            header[0] = (byte)frame.Kind;
            BinaryPrimitives.WriteInt32BigEndian(header[1..], frame.Data.Length);
            output.Advance(5);
        }
    }

    private static string SanitizeActionForLog(string? action)
    {
        if (string.IsNullOrWhiteSpace(action))
        {
            return "<empty>";
        }

        var trimmed = action.Trim();
        var maxLen = Math.Min(trimmed.Length, 32);
        return string.Create(maxLen, trimmed, static (span, src) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                var c = src[i];
                span[i] = char.IsControl(c) ? '_' : c;
            }
        });
    }

    private static void PruneStaleRates(DateTimeOffset nowUtc)
    {
        foreach (var (key, value) in ControlRates)
        {
            var remove = false;
            lock (value.Gate)
            {
                value.Timestamps.RemoveAll(t => nowUtc - t >= RateWindow);
                if (value.Timestamps.Count == 0 && (value.LastActionUtc is null || nowUtc - value.LastActionUtc.Value >= RateWindow))
                {
                    remove = true;
                }
            }

            if (remove)
            {
                ControlRates.TryRemove(key, out _);
            }
        }
    }

    private static bool CheckControlRateLimit(string ip, string loginName, string characterName, DateTimeOffset nowUtc, out int retryAfterSeconds)
    {
        if (ControlRates.Count > RatePruneThreshold)
        {
            PruneStaleRates(nowUtc);
        }

        var key = new ControlRateKey(ip, loginName, characterName);
        if (!ControlRates.TryGetValue(key, out var state))
        {
            if (ControlRates.Count >= MaxControlRateEntries)
            {
                PruneStaleRates(nowUtc);
                if (ControlRates.Count >= MaxControlRateEntries)
                {
                    retryAfterSeconds = 5;
                    return true;
                }
            }

            state = ControlRates.GetOrAdd(key, static _ => new ControlRateState());
        }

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

    private ObjectResult MapSpectatorError(string error) => this.StatusCode(
        error switch
        {
            LiveErrorCodes.SpectatorLimitReached => StatusCodes.Status429TooManyRequests,
            LiveErrorCodes.CharacterNotFound => StatusCodes.Status404NotFound,
            LiveErrorCodes.SpectatorStreamUnavailable => StatusCodes.Status503ServiceUnavailable,
            _ => StatusCodes.Status403Forbidden,
        },
        new { error });

    private IActionResult? CheckPreconditions(string? loginName, string? password, string? characterName, string part, out LiveViewConfig config, out bool isPasswordAuth, bool requireCharacterName = true)
    {
        config = this.Configs.Get();
        isPasswordAuth = false;
        if (!config.Enabled)
        {
            return this.StatusCode(StatusCodes.Status403Forbidden, new { error = LiveErrorCodes.LiveViewDisabled });
        }

        var authMethod = this.Request.Headers[AuthMethodHeaderName].FirstOrDefault();
        var isGoogle = string.Equals(authMethod, "google", StringComparison.OrdinalIgnoreCase);
        isPasswordAuth = string.Equals(authMethod, "password", StringComparison.OrdinalIgnoreCase);
        if (!isGoogle && !isPasswordAuth)
        {
            return this.Unauthorized(new { error = "login" });
        }

        var trimmedLogin = loginName?.Trim() ?? string.Empty;
        if (trimmedLogin.Length is 0 or > LiveCharacterViewLimits.MaxLoginNameLength)
        {
            return this.BadRequest(new { error = LiveErrorCodes.InvalidRequest });
        }

        var trimmedChar = characterName?.Trim() ?? string.Empty;
        if (requireCharacterName)
        {
            if (trimmedChar.Length is 0 or > LiveCharacterViewLimits.MaxCharacterNameLength)
            {
                return this.BadRequest(new { error = LiveErrorCodes.InvalidRequest });
            }
        }
        else if (trimmedChar.Length > LiveCharacterViewLimits.MaxCharacterNameLength)
        {
            return this.BadRequest(new { error = LiveErrorCodes.InvalidRequest });
        }

        if (isPasswordAuth && (string.IsNullOrEmpty(password) || password.Length > 20 || HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(password, DeveloperHub.StateFile, out _)))
        {
            return this.Unauthorized(new { error = "login" });
        }

        _ = part;
        return null;
    }

    private async ValueTask<(LiveViewConfig Config, IActionResult? Failure)> AuthorizeLiveAsync(
        string? loginName,
        string? password,
        string? characterName,
        string part,
        CancellationToken cancellationToken,
        bool requireCharacterName = true,
        bool allowCachedAuth = false,
        bool storeAuthCheck = false)
    {
        if (this.CheckPreconditions(loginName, password, characterName, part, out var cfg, out var isPasswordAuth, requireCharacterName) is { } failure)
        {
            return (cfg, failure);
        }

        if (persistence is not null && configurations is not null)
        {
            var trimmedLogin = loginName!.Trim();
            var sessionId = NormalizeSessionId(this.Request?.Headers[SessionIdHeaderName].FirstOrDefault());
            var authKey = new AuthCheckKey(CurrentSeason, isPasswordAuth ? "password" : "google", trimmedLogin.ToUpperInvariant(), sessionId);
            var secretMac = ComputeAuthSecretMac(authKey, isPasswordAuth ? password : null);
            var nowUtc = AuthClockForTests.GetUtcNow();

            if (allowCachedAuth && TryUseCachedAuthCheck(authKey, secretMac, nowUtc))
            {
                return (cfg, null);
            }

            var gameConfig = await configurations.GetOwnerUnlessSharedHostAsync(cancellationToken).ConfigureAwait(false);
            var shared = SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
            if (isPasswordAuth)
            {
                if (gameConfig is null)
                {
                    InvalidateCachedAuthCheck(authKey);
                    return (cfg, this.Unauthorized(new { error = "login" }));
                }

                try
                {
                    var account = await WebsiteSharedAccountAuth.AuthenticateAccountReadOnlyAsync(
                        persistence,
                        sharedPersistence,
                        gameConfig,
                        trimmedLogin,
                        password,
                        cancellationToken).ConfigureAwait(false);
                    if (account is null)
                    {
                        InvalidateCachedAuthCheck(authKey);
                        return (cfg, this.Unauthorized(new { error = "login" }));
                    }

                    if (storeAuthCheck)
                    {
                        StoreCachedAuthCheck(authKey, secretMac, nowUtc);
                    }
                }
                catch (AccountLoginCaseConflictException ex)
                {
                    InvalidateCachedAuthCheck(authKey);
                    return (cfg, this.Conflict(new { error = "account_case_conflict", messageEn = ex.MessageEn, messageVi = ex.MessageVi }));
                }
            }
            else if (gameConfig is not null)
            {
                using var sharedContext = shared.CreateSharedPlayerContext(gameConfig);
                var sharedAccount = await sharedContext.GetAccountByLoginNameAsync(trimmedLogin, cancellationToken).ConfigureAwait(false);
                if (sharedAccount is null || !WebsiteSharedAccountAuth.IsUsableAccount(sharedAccount))
                {
                    InvalidateCachedAuthCheck(authKey);
                    return (cfg, this.NotFound(new { error = LiveErrorCodes.CharacterNotFound }));
                }

                if (storeAuthCheck)
                {
                    StoreCachedAuthCheck(authKey, secretMac, nowUtc);
                }
            }
        }

        return (cfg, null);
    }

    private IActionResult? CheckVipGate(int currentVipLevel, int requiredVipLevel)
    {
        if (!LiveVipGateRules.IsPartAllowed(currentVipLevel, requiredVipLevel))
        {
            return this.StatusCode(StatusCodes.Status403Forbidden, new
            {
                error = LiveErrorCodes.VipTierRequired,
                requiredVipLevel,
                currentVipLevel,
            });
        }

        return null;
    }

    private IEnumerable<IWebsiteAccountGameServer> LiveServers()
        => servers.Servers.Where(s => s.Type == ServerType.GameServer).OfType<IWebsiteAccountGameServer>();

    private async ValueTask<(LiveCharacterStateReply? Reply, IWebsiteAccountGameServer? Server, IActionResult? Error)> FindStateAsync(string loginName, string characterName, CancellationToken cancellationToken)
    {
        foreach (var server in this.LiveServers())
        {
            var reply = await server.GetLiveCharacterStateAsync(loginName, characterName, CurrentSeason, cancellationToken).ConfigureAwait(false);
            if (reply is not null)
            {
                return (reply, server, null);
            }
        }

        return (null, null, this.NotFound(new { error = LiveErrorCodes.CharacterNotFound }));
    }

    private async ValueTask<(int VipLevel, IActionResult? Error)> ResolveOwnershipAndVipAsync(
        string loginName,
        string characterName,
        int requiredVipTier,
        bool allowPersisted,
        CancellationToken cancellationToken)
    {
        var (reply, _, serverErr) = await this.FindStateAsync(loginName, characterName, cancellationToken).ConfigureAwait(false);
        if (reply is not null)
        {
            return (reply.VipLevel, null);
        }

        if (!allowPersisted || persistence is null || configurations is null)
        {
            return (0, serverErr);
        }

        var shared = SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
        var config = await configurations.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        using var sharedCtx = shared.CreateSharedPlayerContext(config);
        var account = await sharedCtx.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
        if (account is null || account.IsBot || account.State is AccountState.Banned or AccountState.TemporarilyBanned)
        {
            return (0, this.NotFound(new { error = LiveErrorCodes.CharacterNotFound }));
        }

        // The characters, and the VIP which the host gave, belong to the account of the season.
        using var realmCtx = SharedPersistenceResolver.IsSeparateProvider(persistence, shared) ? persistence.CreateNewPlayerContext(config) : null;
        var realmAccount = realmCtx is null ? account : await realmCtx.GetAccountByLoginNameAsync(account.LoginName, cancellationToken).ConfigureAwait(false);
        if (!account.Characters.Concat(realmAccount?.Characters ?? []).Any(c => string.Equals(c.Name, characterName, StringComparison.OrdinalIgnoreCase)))
        {
            return (0, this.NotFound(new { error = LiveErrorCodes.CharacterNotFound }));
        }

        if (requiredVipTier <= 0)
        {
            return (0, null);
        }

        var vipSettings = await PlugInSettings.ReadActiveAsync<VipConfiguration>(persistence, typeof(VipPlugIn), cancellationToken).ConfigureAwait(false);
        var effectiveVip = vipSettings is not null && vipSettings.IsActiveForRealm(HNMO.GameLogic.PlugIns.ClassicRules.Active) ? vipSettings : null;
        return (LiveSessionFacts.GetVipLevel(effectiveVip, realmAccount, account.LoginName, DateTime.UtcNow), null);
    }

    private async ValueTask<int> ResolveAccountVipLevelAsync(string loginName, int requiredVipTier, CancellationToken cancellationToken)
    {
        if (requiredVipTier <= 0 || persistence is null || configurations is null)
        {
            return 0;
        }

        var shared = SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
        var config = await configurations.GetOwnerUnlessSharedHostAsync(cancellationToken).ConfigureAwait(false);
        if (config is null)
        {
            return 0;
        }

        using var sharedCtx = shared.CreateSharedPlayerContext(config);
        var account = await sharedCtx.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false);
        if (account is null)
        {
            return 0;
        }

        using var realmCtx = SharedPersistenceResolver.IsSeparateProvider(persistence, shared) ? persistence.CreateNewPlayerContext(config) : null;
        var realmAccount = realmCtx is null ? account : await realmCtx.GetAccountByLoginNameAsync(account.LoginName, cancellationToken).ConfigureAwait(false);
        var vipSettings = await PlugInSettings.ReadActiveAsync<VipConfiguration>(persistence, typeof(VipPlugIn), cancellationToken).ConfigureAwait(false);
        var effectiveVip = vipSettings is not null && vipSettings.IsActiveForRealm(HNMO.GameLogic.PlugIns.ClassicRules.Active) ? vipSettings : null;
        return LiveSessionFacts.GetVipLevel(effectiveVip, realmAccount, account.LoginName, DateTime.UtcNow);
    }

    private readonly record struct ControlRateKey(string Ip, string LoginName, string CharacterName);

    private sealed class ControlRateKeyComparer : IEqualityComparer<ControlRateKey>
    {
        public static ControlRateKeyComparer Instance { get; } = new();

        public bool Equals(ControlRateKey x, ControlRateKey y)
            => string.Equals(x.Ip, y.Ip, StringComparison.OrdinalIgnoreCase)
               && string.Equals(x.LoginName, y.LoginName, StringComparison.OrdinalIgnoreCase)
               && string.Equals(x.CharacterName, y.CharacterName, StringComparison.OrdinalIgnoreCase);

        public int GetHashCode(ControlRateKey obj)
            => HashCode.Combine(
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.Ip),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.LoginName),
                StringComparer.OrdinalIgnoreCase.GetHashCode(obj.CharacterName));
    }

    private static string NormalizeSessionId(string? rawSessionId)
    {
        var trimmed = rawSessionId?.Trim() ?? string.Empty;
        return trimmed.Length > 128 ? trimmed[..128] : trimmed;
    }

    private static byte[] ComputeAuthSecretMac(AuthCheckKey key, string? password)
    {
        var payload = $"{key.Realm}\0{key.AuthMethod}\0{key.NormalizedLogin}\0{key.SessionId}\0{password ?? string.Empty}";
        return HMACSHA256.HashData(AuthCheckHmacKey, Encoding.UTF8.GetBytes(payload));
    }

    private static bool TryUseCachedAuthCheck(AuthCheckKey key, byte[] expectedMac, DateTimeOffset nowUtc)
    {
        lock (AuthCacheGate)
        {
            if (!AuthChecks.TryGetValue(key, out var entry))
            {
                return false;
            }

            if (entry.ExpiresAtUtc <= nowUtc)
            {
                AuthChecks.Remove(key);
                return false;
            }

            if (!CryptographicOperations.FixedTimeEquals(entry.SecretMac, expectedMac))
            {
                AuthChecks.Remove(key);
                return false;
            }

            return true;
        }
    }

    private static void StoreCachedAuthCheck(AuthCheckKey key, byte[] secretMac, DateTimeOffset nowUtc)
    {
        lock (AuthCacheGate)
        {
            if (AuthChecks.Count >= MaxAuthCacheEntries && !AuthChecks.ContainsKey(key))
            {
                foreach (var expired in AuthChecks.Where(pair => pair.Value.ExpiresAtUtc <= nowUtc).Select(pair => pair.Key).ToArray())
                {
                    AuthChecks.Remove(expired);
                }

                while (AuthChecks.Count >= MaxAuthCacheEntries)
                {
                    var oldest = AuthChecks.OrderBy(pair => pair.Value.Sequence).First().Key;
                    AuthChecks.Remove(oldest);
                }
            }

            AuthChecks[key] = new AuthCheckEntry(secretMac, nowUtc + AuthCheckTtl, ++_authCheckSequence);
        }
    }

    private static void InvalidateCachedAuthCheck(AuthCheckKey key)
    {
        lock (AuthCacheGate)
        {
            AuthChecks.Remove(key);
        }
    }

    private readonly record struct AuthCheckKey(string Realm, string AuthMethod, string NormalizedLogin, string SessionId);

    private sealed record AuthCheckEntry(byte[] SecretMac, DateTimeOffset ExpiresAtUtc, long Sequence);

    private sealed class ControlRateState
    {
        public object Gate { get; } = new();

        public DateTimeOffset? LastActionUtc { get; set; }

        public List<DateTimeOffset> Timestamps { get; } = [];
    }
}
