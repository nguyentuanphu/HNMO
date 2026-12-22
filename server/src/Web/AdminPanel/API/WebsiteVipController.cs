// <copyright file="WebsiteVipController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Security.Cryptography;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>Own-account VIP operations through the authenticated website bridge; mutations require an offline reservation.</summary>
/// <param name="persistence">The account persistence provider.</param>
/// <param name="configurations">The game configuration source.</param>
/// <param name="loginServer">The account-ownership authority.</param>
/// <param name="logger">The operational logger.</param>
/// <param name="state">Optional shared-state override for hosts and isolated tests.</param>
/// <param name="clock">The host clock.</param>
/// <param name="sharedPersistence">Optional shared-account database provider (<c>hnmo</c>).</param>
/// <param name="realm">Optional explicit realm identifier; defaults to <see cref="SharedCoinRealm.Current"/>.</param>
/// <param name="resolveTimeZone">Optional host timezone resolver; defaults to <see cref="HostSettings.CurrentTimeZone"/>.</param>
/// <param name="sharedAccountStore">Optional shared-account store override for isolated secondary-realm tests.</param>
[ApiController]
[Route("api/website/account/vip")]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
[RequiresHubFeature("payments-vip:vip")]
[RequestSizeLimit(2048)]
public sealed class WebsiteVipController(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> configurations,
    ILoginServer loginServer,
    ILogger<WebsiteVipController> logger,
    VipStateStore? state = null,
    TimeProvider? clock = null,
    ISharedPersistenceContextProvider? sharedPersistence = null,
    string? realm = null,
    Func<TimeZoneInfo>? resolveTimeZone = null,
    ISharedAccountStore? sharedAccountStore = null) : ControllerBase
{
    private readonly VipStateStore _state = state ?? VipStateStore.OpenHost();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly Func<TimeZoneInfo> _resolveTimeZone = resolveTimeZone ?? HostSettings.CurrentTimeZone;
    private readonly ISharedAccountStore? _sharedAccountStore = sharedAccountStore;

    /// <summary>Reads the authenticated account's paid VIP status, offers and recovery selection.</summary>
    /// <param name="request">The account credentials and optional retry identifier.</param>
    /// <returns>Safe account-owned state.</returns>
    [HttpPost("state")]
    public Task<IActionResult> StateAsync([FromBody] WebsiteVipRequest request) => this.HandleAsync(request, "state");

    /// <summary>Buys or retries the reviewed offer after authenticating again under an offline reservation.</summary>
    /// <param name="request">The credentials and reviewed offer.</param>
    /// <returns>The current state and a localized-by-the-client outcome.</returns>
    [HttpPost("purchase")]
    public Task<IActionResult> PurchaseAsync([FromBody] WebsiteVipRequest request) => this.HandleAsync(request, "purchase");

    /// <summary>Records the paid subscription's daily coins using the unique Sydney-day reward reference.</summary>
    /// <param name="request">The account credentials.</param>
    /// <returns>The current state and durable credit outcome.</returns>
    [HttpPost("daily")]
    public Task<IActionResult> DailyAsync([FromBody] WebsiteVipRequest request) => this.HandleAsync(request, "daily");

    private ValueTask<Account?> AuthenticateAsync(IPlayerContext context, GameConfiguration configuration, WebsiteVipRequest request, CancellationToken cancellationToken)
        => WebsiteSharedAccountAuth.AuthenticateRealmAccountAsync(persistence, sharedPersistence, context, configuration, request.LoginName, request.Password, cancellationToken);

    private async Task<IActionResult> HandleAsync(WebsiteVipRequest request, string action)
    {
        this.Response.Headers.CacheControl = "no-store";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(this.HttpContext.RequestAborted);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var cancellationToken = deadline.Token;
        var effectiveRealm = SharedCoinRealm.Resolve(realm);
        if ((!string.IsNullOrWhiteSpace(request.Realm) && !string.Equals(SharedCoinRealm.Resolve(request.Realm), effectiveRealm, StringComparison.OrdinalIgnoreCase))
            || (!string.IsNullOrWhiteSpace(request.Season) && !string.Equals(SharedCoinRealm.Resolve(request.Season), effectiveRealm, StringComparison.OrdinalIgnoreCase)))
        {
            return this.BadRequest(new { error = "realm_mismatch", realm = effectiveRealm });
        }

        var reservation = RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
        var reserved = false;
        string? login = null;
        try
        {
            var game = await configurations.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
            var saved = await PlugInSettings.ReadStoredAsync<VipConfiguration>(persistence, typeof(VipPlugIn), cancellationToken).ConfigureAwait(false);
            var configuration = saved.Settings ?? new VipConfiguration();
            if (!saved.IsActive)
            {
                configuration.Enabled = false;
            }

            var wallet = new VipWallet(configuration, this._state, game, logger, effectiveRealm);
            var sharedStore = this._sharedAccountStore ?? SharedAccountStore.Current;
            var trimmedLogin = request.LoginName?.Trim() ?? string.Empty;
            var canonical = sharedStore is not null && trimmedLogin.Length is > 0 and <= 10 && request.Password is { Length: > 0 and <= 20 }
                ? await sharedStore.FindAsync(trimmedLogin, cancellationToken).ConfigureAwait(false)
                : null;
            if (canonical is not null && (string.IsNullOrEmpty(canonical.PasswordHash)
                || canonical.State is AccountState.Banned or AccountState.TemporarilyBanned
                || !BCrypt.Net.BCrypt.Verify(request.Password, canonical.PasswordHash)))
            {
                return this.Unauthorized(new { error = "login" });
            }

            if (action == "state")
            {
                if (sharedStore is not null && canonical is not null)
                {
                    var mirrorReservation = RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
                    if (await loginServer.TryReserveAccountAsync(canonical.LoginName, mirrorReservation).AsTask().WaitAsync(cancellationToken).ConfigureAwait(false))
                    {
                        try
                        {
                            await SeasonSharedAccounts.MirrorAsync(sharedStore, () => persistence.CreateNewPlayerContext(game), canonical.LoginName, cancellationToken).ConfigureAwait(false);
                        }
                        finally
                        {
                            await loginServer.ReleaseAccountReservationAsync(canonical.LoginName, mirrorReservation).ConfigureAwait(false);
                        }
                    }
                }

                using var initial = persistence.CreateNewPlayerContext(game);
                if (await this.AuthenticateAsync(initial, game, request, cancellationToken).ConfigureAwait(false) is not { } initialAccount)
                {
                    return this.Unauthorized(new { error = "login" });
                }

                return await this.ReplyAsync(configuration, wallet, initial, initialAccount, request.OperationId).ConfigureAwait(false);
            }

            string targetLogin;
            if (canonical is not null)
            {
                targetLogin = canonical.LoginName;
            }
            else
            {
                using var initial = persistence.CreateNewPlayerContext(game);
                if (await this.AuthenticateAsync(initial, game, request, cancellationToken).ConfigureAwait(false) is not { } initialAccount)
                {
                    return this.Unauthorized(new { error = "login" });
                }

                targetLogin = initialAccount.LoginName;
            }

            if (action == "purchase" && (request.OperationId is not { } operation || operation == Guid.Empty || request.OfferToken is not { Length: 64 } token || !token.All(Uri.IsHexDigit)))
            {
                return this.BadRequest(new { error = "vip_request" });
            }

            reserved = await loginServer.TryReserveAccountAsync(targetLogin, reservation).AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
            if (!reserved)
            {
                using var initial = persistence.CreateNewPlayerContext(game);
                if (await this.AuthenticateAsync(initial, game, request, cancellationToken).ConfigureAwait(false) is not { } liveAccount)
                {
                    return this.Unauthorized(new { error = "login" });
                }

                return await this.ReplyAsync(configuration, wallet, initial, liveAccount, request.OperationId, "Online").ConfigureAwait(false);
            }

            login = targetLogin;
            if (sharedStore is not null && canonical is not null)
            {
                await SeasonSharedAccounts.MirrorAsync(sharedStore, () => persistence.CreateNewPlayerContext(game), canonical.LoginName, cancellationToken).ConfigureAwait(false);
            }

            using var owned = persistence.CreateNewPlayerContext(game);
            if (await this.AuthenticateAsync(owned, game, request, cancellationToken).ConfigureAwait(false) is not { } current
                || !string.Equals(current.LoginName, targetLogin, StringComparison.OrdinalIgnoreCase))
            {
                return this.Unauthorized(new { error = "login" });
            }

            var nowUtc = VipWallet.TruncateToMicrosecond(this._clock.GetUtcNow().UtcDateTime);
            var resolvedShared = SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
            // A shared store is another database unless it says otherwise (the Shared Host's accounts are its own
            // database): coins are then taken there, never from this realm's copy alone.
            var storeIsSeparate = sharedStore is ISharedPersistenceContextProvider storeProvider
                ? storeProvider.IsSeparateDatabase
                : sharedStore is not null;
            var isSeparateRealm = storeIsSeparate
                || (resolvedShared.IsSeparateDatabase
                    && (SharedPersistenceResolver.IsSeparateProvider(persistence, resolvedShared)
                        || HnmoSeasonInstance.UsesSeparateSharedDatabase()));
            if (action == "purchase")
            {
                if (isSeparateRealm)
                {
                    await WebsiteSharedAccountAuth.ApplyPendingSharedCoinsToRealmAsync(persistence, sharedPersistence, game, current, nowUtc, cancellationToken, owned).ConfigureAwait(false);
                }

                if (!await this.ApplyPendingCoinsAsync(isSeparateRealm ? sharedStore : null, game, owned, current, nowUtc, cancellationToken).ConfigureAwait(false))
                {
                    return await this.ReplyAsync(configuration, wallet, owned, current, request.OperationId, "Pending").ConfigureAwait(false);
                }

                if (isSeparateRealm && sharedStore is not null)
                {
                    await SeasonSharedAccounts.RefreshCanonicalCoinsAsync(sharedStore, current, cancellationToken).ConfigureAwait(false);
                }

                var result = await wallet.PurchaseCoordinatedAsync(
                    owned,
                    current,
                    request.OperationId!.Value,
                    request.LevelId,
                    request.Days,
                    nowUtc,
                    async debitDelta =>
                    {
                        if (isSeparateRealm && !debitDelta.IsZero)
                        {
                            if (sharedStore is not ICoordinatedSharedCoinStore coordinatedStore)
                            {
                                return VipSaveOutcome.AbortedBeforeCommit;
                            }

                            return await SeasonSharedAccounts.SaveVipWithCoordinatedCoinsAsync(
                                coordinatedStore,
                                owned,
                                () => persistence.CreateNewPlayerContext(game),
                                current,
                                request.OperationId!.Value,
                                debitDelta,
                                "website",
                                logger,
                                effectiveRealm,
                                cancellationToken).ConfigureAwait(false);
                        }

                        return await owned.SaveChangesAsync(cancellationToken).ConfigureAwait(false)
                            ? VipSaveOutcome.Saved
                            : VipSaveOutcome.Pending;
                    },
                    request.OfferToken,
                    cancellationToken).ConfigureAwait(false);

                return await this.ReplyAsync(configuration, wallet, owned, current, request.OperationId, result.Status, result.Rule).ConfigureAwait(false);
            }

            // A season whose cash shop is off gives no free coins (owner 2026-11-28, classic play).
            var (_, cashShopOn, _) = await PlugInSettings.ReadStoredAsync<HNMO.GameLogic.CashShop.CashShopSettings>(persistence, typeof(HNMO.GameLogic.CashShop.CashShopFeaturePlugIn), cancellationToken).ConfigureAwait(false);
            var rewards = new VipDailyCoins(persistence, game, wallet, this._state, logger, cashShopOn, this._resolveTimeZone, effectiveRealm);
            VipDailyResult daily;
            if (isSeparateRealm)
            {
                var dailySharedPersistence = this._sharedAccountStore is not null && sharedPersistence is null
                    ? null
                    : resolvedShared;
                daily = await rewards.ClaimSeparateRealmAsync(
                    owned,
                    current,
                    nowUtc,
                    () => owned.SaveChangesAsync(cancellationToken),
                    (hostDay, coinType, amount, grantedBy, reason, ct) =>
                        SeasonSharedAccounts.SettleDailyOutboxAsync(
                            sharedStore,
                            dailySharedPersistence,
                            game,
                            current,
                            hostDay,
                            coinType,
                            amount,
                            nowUtc,
                            grantedBy,
                            reason,
                            effectiveRealm,
                            ct),
                    cancellationToken).ConfigureAwait(false);
            }
            else
            {
                daily = await rewards.ClaimAsync(owned, current, nowUtc, cancellationToken).ConfigureAwait(false);
                if (daily.Status is "DailyApplied" or "AlreadyClaimed")
                {
                    await this.ApplyPendingCoinsAsync(sharedStore, game, owned, current, nowUtc, cancellationToken).ConfigureAwait(false);
                }
            }

            return await this.ReplyAsync(configuration, wallet, owned, current, null, daily.Status, cashShopOn: cashShopOn).ConfigureAwait(false);
        }
        catch (AccountLoginCaseConflictException ex)
        {
            return this.Conflict(new { error = "account_case_conflict", messageEn = ex.MessageEn, messageVi = ex.MessageVi });
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "The own-account VIP operation could not be confirmed.");
            return this.StatusCode(503, new { error = "vip_unavailable" });
        }
        finally
        {
            if (login is not null)
            {
                try
                {
                    await loginServer.ReleaseAccountReservationAsync(login, reservation).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    logger.LogError(exception, "The VIP account reservation needs its normal timeout recovery.");
                }
            }
        }
    }

    private ValueTask<bool> ApplyPendingCoinsAsync(ISharedAccountStore? sharedStore, GameConfiguration game, IPlayerContext owned, Account current, DateTime nowUtc, CancellationToken cancellationToken)
    {
        var beforePending = CoinBalances.Of(current);
        var pendingOpId = Guid.NewGuid();
        var detail = $"vip-pending-coins|{SharedCoinRealm.Current}|{current.LoginName}|{pendingOpId:N}";
        return VipPendingCoins.ApplyAsync(
            owned,
            current,
            nowUtc,
            () => this.SaveOwnedChangesAsync(sharedStore, game, owned, current, beforePending, pendingOpId, "vip-pending-coins", detail, cancellationToken));
    }

    private async ValueTask<bool> SaveOwnedChangesAsync(
        ISharedAccountStore? sharedStore,
        GameConfiguration game,
        IPlayerContext owned,
        Account current,
        CoinBalances beforeCoins,
        Guid operationId,
        string kind,
        string payloadDetail,
        CancellationToken cancellationToken)
    {
        var delta = CoinBalances.Of(current) - beforeCoins;
        if (delta.IsZero || sharedStore is null)
        {
            return await owned.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        if (sharedStore is ICoordinatedSharedCoinStore coordinated)
        {
            var result = await SharedCoinCoordinator.ExecuteAsync(
                coordinated,
                owned,
                () => persistence.CreateNewPlayerContext(game),
                current,
                operationId,
                delta,
                kind,
                "website",
                AssetOperationCommitter.PayloadHash(payloadDetail),
                SharedCoinRealm.Current,
                logger,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            return result.Outcome is SharedCoinCommitOutcome.Committed
                or SharedCoinCommitOutcome.AlreadyCommitted
                or SharedCoinCommitOutcome.CanonicalCommitDeferred;
        }

        var sharedResult = await sharedStore.AddCoinsAndReportAsync(current.LoginName, delta, cancellationToken).ConfigureAwait(false);
        if (sharedResult is not { } change)
        {
            return false;
        }

        var appliedDelta = change.After - change.Before;
        var saved = false;
        try
        {
            saved = await owned.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return saved;
        }
        finally
        {
            if (!saved && appliedDelta != default)
            {
                await sharedStore.AddCoinsAsync(current.LoginName, new CoinBalances(-appliedDelta.WCoinC, -appliedDelta.WCoinP, -appliedDelta.GoblinPoints), cancellationToken).ConfigureAwait(false);
            }
        }
    }

    private async Task<IActionResult> ReplyAsync(VipConfiguration configuration, VipWallet wallet, IPlayerContext context, Account account, Guid? operation, string? status = null, VipRuleResult? rule = null, bool? cashShopOn = null)
    {
        bool coinRewardsAllowed;
        if (cashShopOn is { } known)
        {
            coinRewardsAllowed = known;
        }
        else
        {
            var cancel = this.HttpContext?.RequestAborted ?? CancellationToken.None;
            (_, coinRewardsAllowed, _) = await PlugInSettings.ReadStoredAsync<HNMO.GameLogic.CashShop.CashShopSettings>(persistence, typeof(HNMO.GameLogic.CashShop.CashShopFeaturePlugIn), cancel).ConfigureAwait(false);
        }

        var json = await VipStateWriter.WriteAsync(configuration, this._state, wallet, context, account, VipWallet.TruncateToMicrosecond(this._clock.GetUtcNow().UtcDateTime), operation, status, rule, realm, coinRewardsAllowed, this._resolveTimeZone).ConfigureAwait(false);
        return this.Content(json, "application/json");
    }
}
