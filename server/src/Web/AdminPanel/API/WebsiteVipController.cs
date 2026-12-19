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
/// <param name="sharedAccountStore">Optional shared-account store override for secondary-realm tests.</param>
[ApiController]
[Route("api/website/account/vip")]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
[RequestSizeLimit(2048)]
public sealed class WebsiteVipController(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> configurations,
    ILoginServer loginServer,
    ILogger<WebsiteVipController> logger,
    VipStateStore? state = null,
    TimeProvider? clock = null,
    ISharedAccountStore? sharedAccountStore = null) : ControllerBase
{
    private readonly VipStateStore _state = state ?? VipStateStore.OpenHost();
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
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

    private static async ValueTask<Account?> AuthenticateAsync(IPlayerContext context, WebsiteVipRequest request, CancellationToken cancellationToken)
    {
        if (request.LoginName is not { Length: > 0 and <= 10 } login || request.Password is not { Length: > 0 and <= 20 } password)
        {
            return null;
        }

        var account = await context.GetAccountByLoginNameAsync(login, cancellationToken).ConfigureAwait(false);
        if (account is not { IsBot: false } || account.State is AccountState.Banned or AccountState.TemporarilyBanned || string.IsNullOrEmpty(account.PasswordHash))
        {
            return null;
        }

        return BCrypt.Net.BCrypt.Verify(password, account.PasswordHash) ? account : null;
    }

    private async Task<IActionResult> HandleAsync(WebsiteVipRequest request, string action)
    {
        this.Response.Headers.CacheControl = "no-store";
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(this.HttpContext.RequestAborted);
        deadline.CancelAfter(TimeSpan.FromSeconds(30));
        var cancellationToken = deadline.Token;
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

            var wallet = new VipWallet(configuration, this._state, game, logger);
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
                if (await AuthenticateAsync(initial, request, cancellationToken).ConfigureAwait(false) is not { } account)
                {
                    return this.Unauthorized(new { error = "login" });
                }

                return await this.ReplyAsync(configuration, wallet, initial, account, request.OperationId).ConfigureAwait(false);
            }

            string targetLogin;
            if (canonical is not null)
            {
                targetLogin = canonical.LoginName;
            }
            else
            {
                using var initial = persistence.CreateNewPlayerContext(game);
                if (await AuthenticateAsync(initial, request, cancellationToken).ConfigureAwait(false) is not { } account)
                {
                    return this.Unauthorized(new { error = "login" });
                }

                targetLogin = account.LoginName;
            }

            if (action == "purchase" && (request.OperationId is not { } operation || operation == Guid.Empty || request.OfferToken is not { Length: 64 } token || !token.All(Uri.IsHexDigit)))
            {
                return this.BadRequest(new { error = "vip_request" });
            }

            reserved = await loginServer.TryReserveAccountAsync(targetLogin, reservation).AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
            if (!reserved)
            {
                using var initial = persistence.CreateNewPlayerContext(game);
                if (await AuthenticateAsync(initial, request, cancellationToken).ConfigureAwait(false) is not { } liveAccount)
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
            if (await AuthenticateAsync(owned, request, cancellationToken).ConfigureAwait(false) is not { } current
                || (canonical is null && !string.Equals(current.LoginName, targetLogin, StringComparison.OrdinalIgnoreCase)))
            {
                return this.Unauthorized(new { error = "login" });
            }

            var nowUtc = VipWallet.TruncateToMicrosecond(this._clock.GetUtcNow().UtcDateTime);
            if (action == "purchase")
            {
                if (!await this.ApplyPendingCoinsAsync(sharedStore, game, owned, current, nowUtc, cancellationToken).ConfigureAwait(false))
                {
                    return await this.ReplyAsync(configuration, wallet, owned, current, request.OperationId, "Pending").ConfigureAwait(false);
                }

                var beforePurchase = CoinBalances.Of(current);
                var opId = request.OperationId!.Value;
                var detail = $"vip-purchase|{SharedCoinRealm.Current}|{current.LoginName}|{opId:N}|{request.LevelId}|{request.Days}";
                var result = await wallet.PurchaseAsync(
                    owned,
                    current,
                    opId,
                    request.LevelId,
                    request.Days,
                    nowUtc,
                    () => this.SaveOwnedChangesAsync(sharedStore, game, owned, current, beforePurchase, opId, "vip-purchase", detail, cancellationToken),
                    request.OfferToken,
                    cancellationToken).ConfigureAwait(false);
                return await this.ReplyAsync(configuration, wallet, owned, current, request.OperationId, result.Status, result.Rule).ConfigureAwait(false);
            }

            // A season whose cash shop is off gives no free coins (owner 2026-11-28, classic play).
            var (_, cashShopOn, _) = await PlugInSettings.ReadStoredAsync<HNMO.GameLogic.CashShop.CashShopSettings>(persistence, typeof(HNMO.GameLogic.CashShop.CashShopFeaturePlugIn), cancellationToken).ConfigureAwait(false);
            var rewards = new VipDailyCoins(persistence, game, wallet, this._state, logger, cashShopOn);
            var daily = await rewards.ClaimAsync(owned, current, nowUtc, cancellationToken).ConfigureAwait(false);
            if (daily.Status is "DailyApplied" or "AlreadyClaimed")
            {
                try
                {
                    await this.ApplyPendingCoinsAsync(sharedStore, game, owned, current, nowUtc, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception exception)
                {
                    logger.LogWarning(exception, "VIP daily credit is durable and awaits normal account coin application.");
                }
            }

            return await this.ReplyAsync(configuration, wallet, owned, current, null, daily.Status).ConfigureAwait(false);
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

    private async Task<IActionResult> ReplyAsync(VipConfiguration configuration, VipWallet wallet, IPlayerContext context, Account account, Guid? operation, string? status = null, VipRuleResult? rule = null)
    {
        var json = await VipStateWriter.WriteAsync(configuration, this._state, wallet, context, account, VipWallet.TruncateToMicrosecond(this._clock.GetUtcNow().UtcDateTime), operation, status, rule).ConfigureAwait(false);
        return this.Content(json, "application/json");
    }
}
