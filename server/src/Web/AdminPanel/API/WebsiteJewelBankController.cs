// <copyright file="WebsiteJewelBankController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Security.Cryptography;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Offline;
using HNMO.GameLogic.PlugIns.ActivityLog;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.Seasons;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>
/// Website Jewel Bank API:
/// public rules (<c>GET /api/website/jewel-bank</c>),
/// authenticated account balances (<c>POST /api/website/jewel-bank/account</c>),
/// withdraw to in-game claim (<c>POST /api/website/jewel-bank/withdraw</c>),
/// and clear master skill points (<c>POST /api/website/jewel-bank/clear-master</c>).
/// </summary>
[ApiController]
[Route("api/website/jewel-bank")]
[RequestSizeLimit(2048)]
[RequiresHubFeature("studio-content:rules-balance", allowDisabledJsonOnAnonymousGet: true)]
public sealed class WebsiteJewelBankController(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> gameConfigurationSource,
    ILoginServer loginServer,
    IServerProvider serverProvider,
    ILogger<WebsiteJewelBankController> logger,
    ISharedPersistenceContextProvider? sharedPersistence = null) : ControllerBase
{
    private const int RequestDeadlineSeconds = 30;
    private const int MaxWithdrawBatch = 50;

    /// <summary>Gets public Jewel Bank rules.</summary>
    /// <returns>Plain-ASCII JSON.</returns>
    [HttpGet]
    [AllowAnonymous]
    public async Task<IActionResult> GetAsync()
    {
        this.Response.Headers.CacheControl = "no-store";
        using var deadline = this.CreateBoundedDeadline();
        var cancellationToken = deadline.Token;
        if (await this.EngineAsync(cancellationToken).ConfigureAwait(false) is not { Configuration.AllowWebsite: true } engine)
        {
            return this.Content("{\"v\":1,\"enabled\":false}", "application/json");
        }

        return this.Content(JewelBankStateWriter.WritePublic(engine), "application/json");
    }

    /// <summary>Gets an account's Jewel Bank balances, pending deliveries, and character master-point summaries.</summary>
    /// <param name="request">Credentials.</param>
    /// <returns>Account Jewel Bank JSON.</returns>
    [HttpPost("account")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public async Task<IActionResult> AccountAsync([FromBody] JewelBankAccountRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (request is null)
        {
            return this.BadRequest(new { error = "request" });
        }

        using var deadline = this.CreateBoundedDeadline();
        var cancellationToken = deadline.Token;
        if (await this.EngineAsync(cancellationToken).ConfigureAwait(false) is not { Configuration.AllowWebsite: true } engine)
        {
            return this.StatusCode(403, new { error = "off" });
        }

        try
        {
            var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
            using var context = persistence.CreateNewPlayerContext(configuration);
            if (await this.AuthenticateAsync(context, configuration, request.LoginName, request.Password, cancellationToken).ConfigureAwait(false) is not { } account)
            {
                return this.Unauthorized(new { error = "login" });
            }

            return this.Content(await this.SerializeAccountResponseAsync(engine, account, cancellationToken).ConfigureAwait(false), "application/json");
        }
        catch (AccountLoginCaseConflictException ex)
        {
            return this.Conflict(new { error = "account_case_conflict", messageEn = ex.MessageEn, messageVi = ex.MessageVi });
        }
    }

    /// <summary>Withdraws banked jewels into the player's pending in-game claim queue (delivered automatically on next login or Shift+B).</summary>
    /// <param name="request">Credentials, jewel key, and quantity.</param>
    /// <returns>Updated account state and result code.</returns>
    [HttpPost("withdraw")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public async Task<IActionResult> WithdrawAsync([FromBody] JewelBankWithdrawRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (request is null)
        {
            return this.BadRequest(new { error = "request" });
        }

        using var deadline = this.CreateBoundedDeadline();
        var cancellationToken = deadline.Token;
        if (await this.EngineAsync(cancellationToken).ConfigureAwait(false) is not { Configuration.AllowWebsite: true } engine)
        {
            return this.StatusCode(403, new { error = "off" });
        }

        try
        {
            var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
            using var context = persistence.CreateNewPlayerContext(configuration);
            if (await this.AuthenticateAsync(context, configuration, request.LoginName, request.Password, cancellationToken).ConfigureAwait(false) is not { } account)
            {
                return this.Unauthorized(new { error = "login" });
            }

            if (request.Quantity <= 0)
            {
                return this.BadRequest(new { error = "quantity" });
            }

            var key = request.JewelKey?.Trim() ?? string.Empty;
            if (key.Length > 64)
            {
                return this.BadRequest(new { error = "jewelKey" });
            }

            var qty = Math.Clamp(request.Quantity, 1, MaxWithdrawBatch);

            // The account's entries of the old JSON state file go into the database first (once; safe to repeat).
            await JewelBankDatabaseImport.RunAsync(persistence, configuration, engine.Store, dryRun: false, account.LoginName, account.GetId()).ConfigureAwait(false);
            if (engine.FindByKey(key) is not { } jewel)
            {
                return this.Content(
                    await this.SerializeAccountResponseAsync(engine, account, cancellationToken, nameof(JewelBankResult.JewelNotAllowed), "Insufficient banked jewels or invalid jewel.", "Số dư ngọc không đủ hoặc loại ngọc không hợp lệ.").ConfigureAwait(false),
                    "application/json");
            }

            // The bank is debited and the delivery written in one transaction. The caller's operation id makes a retry of
            // the same request (e.g. after a lost answer) find the first one instead of withdrawing again.
            var operationId = request.OperationId is { } given && given != Guid.Empty ? given : Guid.NewGuid();
            var payload = $"web-withdraw|{jewel.Key}:{qty}";
            var operation = new AssetOperationRequest(
                operationId,
                account.GetId(),
                JewelBankPlugIn.WebsiteWithdrawKind,
                JewelBankPlugIn.PayloadHash(payload),
                "website",
                payload,
                [new JewelBankDelta(jewel.Key, -qty, int.MaxValue)],
                jewel.Key,
                qty);
            AssetCommitStatus status;
            try
            {
                status = await context.SaveChangesWithAssetOperationAsync(operation, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // The answer of the commit may be lost: what the database holds decides.
                logger.LogWarning(ex, "Jewel Bank (website): the withdrawal {Operation} of {Login} failed or lost its answer.", operationId, account.LoginName);
                AssetOperation? receipt;
                try
                {
                    using var check = persistence.CreateNewPlayerContext(configuration);
                    receipt = await check.GetAssetOperationAsync(operationId, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception verifyEx) when (verifyEx is not OperationCanceledException)
                {
                    logger.LogError(verifyEx, "Jewel Bank (website): could not verify withdrawal {Operation} of {Login}.", operationId, account.LoginName);
                    return this.StatusCode(503, new { error = "retry", operationId });
                }

                if (receipt is null)
                {
                    return this.StatusCode(503, new { error = "retry", operationId });
                }

                status = receipt.PayloadHash == operation.PayloadHash ? AssetCommitStatus.AlreadyCommitted : AssetCommitStatus.Conflict;
            }

            if (status == AssetCommitStatus.Conflict)
            {
                return this.Conflict(new { error = "operationId", operationId });
            }

            if (status == AssetCommitStatus.Refused)
            {
                return this.Content(
                    await this.SerializeAccountResponseAsync(engine, account, cancellationToken, nameof(JewelBankResult.InsufficientBalance), "Insufficient banked jewels or invalid jewel.", "Số dư ngọc không đủ hoặc loại ngọc không hợp lệ.").ConfigureAwait(false),
                    "application/json");
            }

            logger.LogInformation("Jewel Bank (website): {Login} queued {Qty} x {Key} for in-game delivery.", account.LoginName, qty, key);
            await this.RefreshOnlineSafeAsync(account.LoginName, cancellationToken).ConfigureAwait(false);
            return this.Content(
                await this.SerializeAccountResponseAsync(engine, account, cancellationToken, "Queued", $"Withdrew {qty} × {key}! Claim automatically on next login or press Shift+B.", $"Đã rút {qty} × {key}! Tự động nhận khi vào game hoặc bấm Shift+B.").ConfigureAwait(false),
                "application/json");
        }
        catch (AccountLoginCaseConflictException ex)
        {
            return this.Conflict(new { error = "account_case_conflict", messageEn = ex.MessageEn, messageVi = ex.MessageVi });
        }
    }

    /// <summary>Clears and refunds master skill points for an offline character.</summary>
    /// <param name="request">Credentials and character name.</param>
    /// <returns>Updated account state and result code.</returns>
    [HttpPost("clear-master")]
    [Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
    public async Task<IActionResult> ClearMasterAsync([FromBody] JewelBankClearMasterRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (request is null)
        {
            return this.BadRequest(new { error = "request" });
        }

        using var deadline = this.CreateBoundedDeadline();
        var cancellationToken = deadline.Token;
        if (await this.EngineAsync(cancellationToken).ConfigureAwait(false) is not { Configuration.AllowWebsite: true } engine)
        {
            return this.StatusCode(403, new { error = "off" });
        }

        if (!engine.Configuration.AllowClearMasterSkills)
        {
            return this.StatusCode(403, new { error = "clearDisabled" });
        }

        GameConfiguration configuration;
        Account checkedAccount;
        try
        {
            configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
            using var check = persistence.CreateNewPlayerContext(configuration);
            if (await this.AuthenticateAsync(check, configuration, request.LoginName, request.Password, cancellationToken).ConfigureAwait(false) is not { } authAccount)
            {
                return this.Unauthorized(new { error = "login" });
            }

            if (string.IsNullOrWhiteSpace(request.Character)
                || request.Character.Length > 20
                || authAccount.Characters.All(c => !string.Equals(c.Name, request.Character, StringComparison.Ordinal)))
            {
                return this.BadRequest(new { error = "character" });
            }

            checkedAccount = authAccount;
        }
        catch (AccountLoginCaseConflictException ex)
        {
            return this.Conflict(new { error = "account_case_conflict", messageEn = ex.MessageEn, messageVi = ex.MessageVi });
        }

        var login = checkedAccount.LoginName;
        var characterName = request.Character;
        if (await this.IsAccountBusyOnServersAsync(login, cancellationToken).ConfigureAwait(false))
        {
            return this.Content(
                await this.SerializeAccountResponseAsync(engine, checkedAccount, cancellationToken, "Online", "Log out of the game before clearing master skills on the website.", "Hãy thoát game trước khi tẩy điểm master trên website.").ConfigureAwait(false),
                "application/json");
        }

        var reservation = RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
        var reserveTask = loginServer.TryReserveAccountAsync(login, reservation).AsTask();
        bool reserved;
        try
        {
            reserved = await reserveTask.WaitAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            // Release cleanly if TryReserveAccountAsync completed (or later completes) with true after cancellation raced.
            if (reserveTask.IsCompletedSuccessfully)
            {
                if (await reserveTask.ConfigureAwait(false))
                {
                    await ReleaseReservationSafelyAsync(loginServer, login, reservation, logger).ConfigureAwait(false);
                }
            }
            else
            {
                _ = ReleaseReservationWhenReserveCompletesAsync(loginServer, login, reservation, reserveTask, logger);
            }

            throw;
        }

        if (!reserved)
        {
            Account? readAccount = null;
            using (var readCtx = persistence.CreateNewPlayerContext(configuration))
            {
                readAccount = await readCtx.GetAccountByLoginNameAsync(login, cancellationToken).ConfigureAwait(false);
            }

            return this.Content(
                await this.SerializeAccountResponseAsync(engine, readAccount ?? checkedAccount, cancellationToken, "Online", "Log out of the game before clearing master skills on the website.", "Hãy thoát game trước khi tẩy điểm master trên website.").ConfigureAwait(false),
                "application/json");
        }

        try
        {
            if (await this.IsAccountBusyOnServersAsync(login, cancellationToken).ConfigureAwait(false))
            {
                var busyAccount = await this.ReadFreshAccountOrFallbackAsync(configuration, login, checkedAccount, cancellationToken).ConfigureAwait(false);
                return this.Content(
                    await this.SerializeAccountResponseAsync(engine, busyAccount, cancellationToken, "Online", "Log out of the game before clearing master skills on the website.", "Hãy thoát game trước khi tẩy điểm master trên website.").ConfigureAwait(false),
                    "application/json");
            }

            using var context = persistence.CreateNewPlayerContext(configuration);
            var account = await context.GetAccountByLoginNameAsync(login, cancellationToken).ConfigureAwait(false);
            var character = account?.Characters.FirstOrDefault(c => string.Equals(c.Name, characterName, StringComparison.Ordinal));
            if (account is null || character is null)
            {
                return this.BadRequest(new { error = "character" });
            }

            var spent = ResetApplier.CountSpentMasterPoints(character);
            if (spent <= 0)
            {
                return this.Content(
                    await this.SerializeAccountResponseAsync(engine, account, cancellationToken, "NothingToClear", "Character has no spent master points.", "Nhân vật chưa cộng điểm master nào.").ConfigureAwait(false),
                    "application/json");
            }

            var zen = Math.Max(0, engine.Configuration.ClearMasterZen);
            if ((character.Inventory?.Money ?? 0) < zen)
            {
                return this.Content(
                    await this.SerializeAccountResponseAsync(engine, account, cancellationToken, "NotEnoughZen", $"Need {zen:N0} Zen.", $"Cần {zen:N0} Zen.").ConfigureAwait(false),
                    "application/json");
            }

            ISharedPersistenceContextProvider resolvedShared;
            try
            {
                resolvedShared = SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
            }
            catch (InvalidOperationException ex)
            {
                logger.LogError(ex, "Jewel Bank (website): shared account store unavailable during ClearMaster for {Login}.", login);
                return this.StatusCode(503, new { error = "unavailable" });
            }

            var isSeparateRealm = resolvedShared.IsSeparateDatabase
                && (SharedPersistenceResolver.IsSeparateProvider(persistence, resolvedShared)
                    || HnmoSeasonInstance.UsesSeparateSharedDatabase());
            var sharedStore = (resolvedShared as ISharedAccountStore) ?? SharedAccountStore.Current;
            var nowUtc = DateTime.UtcNow;
            if (isSeparateRealm)
            {
                await WebsiteSharedAccountAuth.ApplyPendingSharedCoinsToRealmAsync(
                    persistence,
                    sharedPersistence,
                    configuration,
                    account,
                    nowUtc,
                    cancellationToken,
                    context).ConfigureAwait(false);
                await SeasonSharedAccounts.RefreshCanonicalCoinsAsync(sharedStore, account, cancellationToken).ConfigureAwait(false);
            }

            var coins = Math.Max(0, engine.Configuration.ClearMasterCoins);
            var coinType = engine.Configuration.ClearMasterCoinType;
            if (coins > 0 && !Enum.IsDefined(coinType))
            {
                return this.BadRequest(new { error = "coinType" });
            }

            var plan = new ResetPlan();
            if (coins > 0)
            {
                plan.Coins.Add(new ResetCoinCost(coinType, coins));
            }

            if (!ResetApplier.TryTakeCoins(account, plan))
            {
                return this.Content(
                    await this.SerializeAccountResponseAsync(engine, account, cancellationToken, "NotEnoughCoins", "Insufficient coins.", "Không đủ coin.").ConfigureAwait(false),
                    "application/json");
            }

            if (zen > 0)
            {
                character.Inventory!.Money -= zen;
            }

            var refunded = await ResetApplier.ClearMasterSkillsOfflineAsync(character, context).ConfigureAwait(false);
            ResetCoinHistory.Record(context, account, plan, CashShopBalanceReason.ClearMaster);
            var (succeeded, failureResult, failureHttpResult) = await this.CommitClearMasterAsync(
                context,
                configuration,
                resolvedShared,
                sharedStore,
                isSeparateRealm,
                account,
                character.Name,
                coins,
                coinType,
                cancellationToken).ConfigureAwait(false);
            if (!succeeded)
            {
                if (failureHttpResult is not null)
                {
                    return failureHttpResult;
                }

                var freshAccount = await this.ReadFreshAccountOrFallbackAsync(configuration, login, account, cancellationToken).ConfigureAwait(false);
                if (string.Equals(failureResult, "NotEnoughCoins", StringComparison.Ordinal))
                {
                    return this.Content(
                        await this.SerializeAccountResponseAsync(engine, freshAccount, cancellationToken, "NotEnoughCoins", "Insufficient coins.", "Không đủ coin.").ConfigureAwait(false),
                        "application/json");
                }

                return this.Content(
                    await this.SerializeAccountResponseAsync(engine, freshAccount, cancellationToken, "Failed", "Could not save master skill reset; please try again.", "Không thể lưu tẩy điểm master; vui lòng thử lại.").ConfigureAwait(false),
                    "application/json");
            }

            engine.RecordClearMaster(login, character.Name, refunded, "website", nowUtc);
            var activityCfg = serverProvider.Servers
                .OfType<IGameServerContextProvider>()
                .Select(s => ActivityLogPlugIn.Get(s.Context)?.Configuration)
                .FirstOrDefault(c => c is not null);
            ActivityLogPlugIn.RecordExternal(
                new ActivityLogEntry
                {
                    Id = $"jb-web-clr-{Guid.NewGuid():N}",
                    TimestampUtc = nowUtc,
                    Kind = ActivityKind.Administration,
                    Account = login,
                    Character = character.Name,
                    ZenDelta = -zen,
                    Details = $"Cleared {refunded} master point(s) via website Jewel Bank (fee: {zen:N0} Zen, {coins} {coinType}).",
                },
                activityCfg?.FileName,
                activityCfg?.RetentionDays ?? 30);
            return this.Content(
                await this.SerializeAccountResponseAsync(engine, account, cancellationToken, "ClearedMaster", $"Refunded {refunded} master point(s) on {character.Name}.", $"Đã hoàn {refunded} điểm master cho {character.Name}.").ConfigureAwait(false),
                "application/json");
        }
        catch (AccountLoginCaseConflictException ex)
        {
            return this.Conflict(new { error = "account_case_conflict", messageEn = ex.MessageEn, messageVi = ex.MessageVi });
        }
        finally
        {
            await ReleaseReservationSafelyAsync(loginServer, login, reservation, logger).ConfigureAwait(false);
        }
    }

    private static async Task ReleaseReservationSafelyAsync(ILoginServer loginServer, string login, int reservation, ILogger logger)
    {
        try
        {
            await loginServer.ReleaseAccountReservationAsync(login, reservation).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Jewel Bank (website): could not release reservation for {Login}.", login);
        }
    }

    private static async Task ReleaseReservationWhenReserveCompletesAsync(
        ILoginServer loginServer,
        string login,
        int reservation,
        Task<bool> reserveTask,
        ILogger logger)
    {
        try
        {
            if (await reserveTask.ConfigureAwait(false))
            {
                await ReleaseReservationSafelyAsync(loginServer, login, reservation, logger).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.LogDebug(ex, "Jewel Bank (website): canceled reservation task faulted for {Login}.", login);
        }
    }

    private static bool IsContextUnavailable(IGameContext context) =>
        context is GameContext { ArePeriodicTasksStopped: true }
            or AsyncDisposable { IsDisposing: true }
            or Disposable { IsDisposed: true };

    private static CoinBalances CoinDelta(CashShopCoinType coinType, int amount) => coinType switch
    {
        CashShopCoinType.WCoinC => new CoinBalances(amount, 0, 0),
        CashShopCoinType.WCoinP => new CoinBalances(0, amount, 0),
        CashShopCoinType.GoblinPoints => new CoinBalances(0, 0, amount),
        _ => throw new ArgumentOutOfRangeException(nameof(coinType), coinType, null),
    };

    private static int GetCoinBalance(CoinBalances balances, CashShopCoinType coinType) => coinType switch
    {
        CashShopCoinType.WCoinC => balances.WCoinC,
        CashShopCoinType.WCoinP => balances.WCoinP,
        CashShopCoinType.GoblinPoints => balances.GoblinPoints,
        _ => throw new ArgumentOutOfRangeException(nameof(coinType), coinType, null),
    };

    private CancellationTokenSource CreateBoundedDeadline()
    {
        var aborted = this.HttpContext?.RequestAborted ?? CancellationToken.None;
        var deadline = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        deadline.CancelAfter(TimeSpan.FromSeconds(RequestDeadlineSeconds));
        return deadline;
    }

    private ValueTask<Account?> AuthenticateAsync(IPlayerContext context, GameConfiguration configuration, string? loginName, string? password, CancellationToken cancellationToken)
        => WebsiteSharedAccountAuth.AuthenticateRealmAccountAsync(persistence, sharedPersistence, context, configuration, loginName, password, cancellationToken);

    private async ValueTask<(bool Succeeded, string? FailureResult, IActionResult? FailureHttpResult)> CommitClearMasterAsync(
        IPlayerContext context,
        GameConfiguration configuration,
        ISharedPersistenceContextProvider resolvedShared,
        ISharedAccountStore? sharedStore,
        bool isSeparateRealm,
        Account account,
        string characterName,
        int coins,
        CashShopCoinType coinType,
        CancellationToken cancellationToken)
    {
        if (!isSeparateRealm || coins <= 0)
        {
            var saved = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return saved ? (true, null, null) : (false, "Failed", null);
        }

        var login = account.LoginName;
        var debitDelta = CoinDelta(coinType, -coins);
        if (sharedStore is ICoordinatedSharedCoinStore coordinatedStore)
        {
            var operationId = Guid.NewGuid();
            var realm = SharedCoinRealm.Current;
            var payload = $"{realm}|jb-clear-master|{login}|{characterName}|{operationId:N}|{debitDelta.WCoinC},{debitDelta.WCoinP},{debitDelta.GoblinPoints}";
            SharedCoinCommitResult commitResult;
            try
            {
                commitResult = await SharedCoinCoordinator.ExecuteAsync(
                    coordinatedStore,
                    context,
                    () => persistence.CreateNewPlayerContext(configuration),
                    account,
                    operationId,
                    debitDelta,
                    "jb-clear-master",
                    "website",
                    JewelBankPlugIn.PayloadHash(payload),
                    realm,
                    logger,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Jewel Bank (website): coordinated ClearMaster failed for {Login} ({OperationId}).", login, operationId);
                return (false, null, this.StatusCode(503, new { error = "retry", operationId }));
            }

            return commitResult.Outcome switch
            {
                SharedCoinCommitOutcome.Committed or SharedCoinCommitOutcome.AlreadyCommitted or SharedCoinCommitOutcome.CanonicalCommitDeferred
                    => (true, null, null),
                SharedCoinCommitOutcome.Refused
                    => commitResult.Gid is null ? (false, "NotEnoughCoins", null) : (false, "Failed", null),
                SharedCoinCommitOutcome.Conflict
                    => (false, null, this.Conflict(new { error = "operationId", operationId })),
                _
                    => (false, null, this.StatusCode(503, new { error = "retry", operationId })),
            };
        }

        if (sharedStore is not null)
        {
            if (await sharedStore.FindAsync(login, cancellationToken).ConfigureAwait(false) is not { } before
                || GetCoinBalance(before.Coins, coinType) < coins)
            {
                return (false, "NotEnoughCoins", null);
            }

            if (await sharedStore.AddCoinsAndReportAsync(login, debitDelta, cancellationToken).ConfigureAwait(false) is not { } change)
            {
                return (false, "NotEnoughCoins", null);
            }

            var applied = change.After - change.Before;
            if (GetCoinBalance(applied, coinType) != -coins)
            {
                await this.UndoSharedStoreDeltaSafelyAsync(sharedStore, login, applied).ConfigureAwait(false);
                return (false, "NotEnoughCoins", null);
            }

            change.After.ApplyTo(account);
            bool localSaved;
            try
            {
                localSaved = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                await this.UndoSharedStoreDeltaSafelyAsync(sharedStore, login, applied).ConfigureAwait(false);
                throw;
            }

            if (!localSaved)
            {
                await this.UndoSharedStoreDeltaSafelyAsync(sharedStore, login, applied).ConfigureAwait(false);
                return (false, "Failed", null);
            }

            return (true, null, null);
        }

        if (SharedPersistenceResolver.IsSeparateProvider(persistence, resolvedShared))
        {
            using (var sharedCtx = resolvedShared.CreateNewPlayerContext(configuration))
            {
                if (await sharedCtx.GetAccountByLoginNameAsync(login, cancellationToken).ConfigureAwait(false) is not { } sharedAccount
                    || !WebsiteSharedAccountAuth.IsUsableAccount(sharedAccount))
                {
                    return (false, "Failed", null);
                }

                var currentSharedCoins = sharedAccount.GetCashShopCoins(coinType);
                if (currentSharedCoins < coins)
                {
                    return (false, "NotEnoughCoins", null);
                }

                sharedAccount.SetCashShopCoins(coinType, checked(currentSharedCoins - coins));
                if (!await sharedCtx.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
                {
                    return (false, "Failed", null);
                }

                CoinBalances.Of(sharedAccount).ApplyTo(account);
            }

            bool localSaved;
            try
            {
                localSaved = await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception)
            {
                await this.RefundSeparateProviderSafelyAsync(resolvedShared, configuration, login, coinType, coins).ConfigureAwait(false);
                throw;
            }

            if (!localSaved)
            {
                await this.RefundSeparateProviderSafelyAsync(resolvedShared, configuration, login, coinType, coins).ConfigureAwait(false);
                return (false, "Failed", null);
            }

            return (true, null, null);
        }

        return (false, null, this.StatusCode(503, new { error = "unavailable" }));
    }

    private async ValueTask UndoSharedStoreDeltaSafelyAsync(ISharedAccountStore store, string login, CoinBalances applied)
    {
        if (applied.IsZero)
        {
            return;
        }

        try
        {
            var undo = new CoinBalances(-applied.WCoinC, -applied.WCoinP, -applied.GoblinPoints);
            await store.AddCoinsAsync(login, undo, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Jewel Bank (website): could not refund shared coin debit for {Login} after local ClearMaster failure.", login);
        }
    }

    private async ValueTask RefundSeparateProviderSafelyAsync(
        ISharedPersistenceContextProvider resolvedShared,
        GameConfiguration configuration,
        string login,
        CashShopCoinType coinType,
        int coins)
    {
        try
        {
            using var sharedCtx = resolvedShared.CreateNewPlayerContext(configuration);
            if (await sharedCtx.GetAccountByLoginNameAsync(login, CancellationToken.None).ConfigureAwait(false) is { } sharedAccount)
            {
                var updated = checked((int)Math.Min((long)sharedAccount.GetCashShopCoins(coinType) + coins, int.MaxValue));
                sharedAccount.SetCashShopCoins(coinType, updated);
                await sharedCtx.SaveChangesAsync(CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Jewel Bank (website): could not refund canonical ClearMaster coins for {Login} after local save failure.", login);
        }
    }

    private async ValueTask<Account> ReadFreshAccountOrFallbackAsync(
        GameConfiguration configuration,
        string login,
        Account fallback,
        CancellationToken cancellationToken)
    {
        try
        {
            using var readCtx = persistence.CreateNewPlayerContext(configuration);
            return await readCtx.GetAccountByLoginNameAsync(login, cancellationToken).ConfigureAwait(false) ?? fallback;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Jewel Bank (website): could not reload account state for {Login}.", login);
            return fallback;
        }
    }

    private async ValueTask<bool> IsAccountBusyOnServersAsync(string login, CancellationToken cancellationToken)
    {
        foreach (var ctx in serverProvider.Servers
            .OfType<IGameServerContextProvider>()
            .Select(s => s.Context)
            .Concat(ResetOptionsPlugIn.KnownContexts())
            .Distinct())
        {
            if (IsContextUnavailable(ctx))
            {
                continue;
            }

            try
            {
                if (ctx.OfflinePlayerManager?.IsActive(login) == true)
                {
                    return true;
                }

                var players = await ctx.GetPlayersAsync().AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
                if (players is not null && players.Any(p => p is not OfflinePlayer && !p.IsTemplatePlayer && string.Equals(p.Account?.LoginName, login, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "Jewel Bank (website): skipped unavailable server context while checking activity for {Login}.", login);
            }
        }

        return false;
    }

    private async Task<string> SerializeAccountResponseAsync(
        JewelBankEngine engine,
        Account account,
        CancellationToken cancellationToken,
        string? result = null,
        string? messageEn = null,
        string? messageVi = null)
    {
        var (balances, pending) = await this.ReadBankAsync(account, cancellationToken).ConfigureAwait(false);
        var stateJson = JewelBankStateWriter.WriteAccountState(engine, balances, pending, 0, 0, bagJewels: null, result, messageEn, messageVi, account.LoginName);
        var busy = await this.IsAccountBusyOnServersAsync(account.LoginName, cancellationToken).ConfigureAwait(false);
        if (!busy)
        {
            try
            {
                var snap = await loginServer.GetSnapshotAsync().AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
                busy = snap is not null && snap.Keys.Any(k => string.Equals(k, account.LoginName, StringComparison.OrdinalIgnoreCase));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Ignore snapshot failures.
            }
        }

        var charsJson = System.Text.Json.JsonSerializer.Serialize(account.Characters.OrderBy(c => c.CharacterSlot).Select(c => new
        {
            name = c.Name,
            masterFreePoints = c.MasterLevelUpPoints,
            masterSpentPoints = ResetApplier.CountSpentMasterPoints(c),
            zen = c.Inventory?.Money ?? 0,
        }));

        return $"{{\"v\":1,\"busy\":{(busy ? "true" : "false")},\"state\":{stateJson},\"characters\":{charsJson}}}";
    }

    private async Task RefreshOnlineSafeAsync(string login, CancellationToken cancellationToken)
    {
        foreach (var ctx in serverProvider.Servers.OfType<IGameServerContextProvider>().Select(s => s.Context).Distinct())
        {
            if (IsContextUnavailable(ctx))
            {
                continue;
            }

            try
            {
                var plugIn = JewelBankPlugIn.Get(ctx);
                if (plugIn is null)
                {
                    continue;
                }

                var players = await ctx.GetPlayersAsync().AsTask().WaitAsync(cancellationToken).ConfigureAwait(false);
                if (players is null)
                {
                    continue;
                }

                foreach (var p in players.Where(p => string.Equals(p.Account?.LoginName, login, StringComparison.OrdinalIgnoreCase)))
                {
                    await plugIn.SendStateAsync(p, requested: false).ConfigureAwait(false);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Jewel Bank (website): could not refresh live state for {Login} after withdrawal.", login);
            }
        }
    }

    private async Task<JewelBankEngine?> EngineAsync(CancellationToken cancellationToken)
    {
        var configuration = await PlugInSettings.ReadActiveAsync<JewelBankConfiguration>(persistence, typeof(JewelBankPlugIn), () => new JewelBankConfiguration(), cancellationToken).ConfigureAwait(false);
        return configuration is null ? null : new JewelBankEngine(configuration, JewelBankStore.Open(configuration.FileName), enabled: true);
    }

    /// <summary>Reads an account's balances and waiting deliveries from the database, with a context of their own.</summary>
    /// <param name="account">The account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The balances and the waiting deliveries.</returns>
    private async Task<(IReadOnlyDictionary<string, int> Balances, IReadOnlyList<(string Id, string Key, int Quantity)> Pending)> ReadBankAsync(Account account, CancellationToken cancellationToken)
    {
        var configuration = await gameConfigurationSource.GetOwnerAsync(Guid.Empty, cancellationToken).ConfigureAwait(false);
        using var context = persistence.CreateNewPlayerContext(configuration);
        var accountId = account.GetId();
        var balances = await context.GetJewelBankBalancesAsync(accountId, cancellationToken).ConfigureAwait(false);
        var pending = (await context.GetPendingAssetOperationsAsync(accountId, cancellationToken).ConfigureAwait(false))
            .Where(operation => operation.Kind == JewelBankPlugIn.WebsiteWithdrawKind && operation.PendingKey is not null)
            .Select(operation => (operation.Id.ToString("N"), operation.PendingKey!, operation.PendingCount))
            .ToList();
        return (balances, pending);
    }
}
