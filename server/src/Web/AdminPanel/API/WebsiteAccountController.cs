// <copyright file="WebsiteAccountController.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic;
using HNMO.GameLogic.Attributes;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.PlugIns;
using HNMO.GameLogic.PlugIns.AccountSafety;
using HNMO.GameLogic.PlugIns.Escrow;
using HNMO.GameLogic.PlugIns.GiftBox;
using HNMO.GameLogic.PlugIns.GiftCodes;
using HNMO.GameLogic.PlugIns.ItemMarket;
using HNMO.GameLogic.PlugIns.JewelBank;
using HNMO.GameLogic.PlugIns.ResetOptions;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Integrity;
using HNMO.Interfaces;
using HNMO.Persistence;
using HNMO.Web.AdminPanel.Auth;
using HNMO.Web.AdminPanel.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging;

/// <summary>
/// Reads and updates the player's own account through the trusted website bridge. Both an operator API key and the
/// player's password are required; knowing another account's name does not authorize reading it.
/// </summary>
/// <param name="persistence">The account persistence provider.</param>
/// <param name="configurations">The game configuration source.</param>
/// <param name="loginServer">The authoritative online state and account reservations.</param>
/// <param name="servers">The read channels of the known game servers.</param>
/// <param name="logger">The security-event logger, which never receives passwords.</param>
[ApiController]
[Route("api/website/account")]
[Authorize(AuthenticationSchemes = ApiKeyAuthenticationDefaults.ApiSchemes, Policy = AdminPolicies.AuthenticatedOperator)]
public sealed class WebsiteAccountController(
    IPersistenceContextProvider persistence,
    IDataSource<GameConfiguration> configurations,
    ILoginServer loginServer,
    IServerProvider servers,
    ILogger<WebsiteAccountController> logger,
    ISharedPersistenceContextProvider? sharedPersistence = null) : ControllerBase
{
    private const int PageSize = 20;
    private const int StoragePreviewSize = 48;

    /// <summary>Reads a password-authenticated account overview without secrets or other accounts' grants.</summary>
    /// <param name="request">The player's credentials and history page.</param>
    /// <returns>A persisted snapshot, or a machine-readable refusal for the bilingual website.</returns>
    [HttpPost("overview")]
    public async ValueTask<IActionResult> OverviewAsync([FromBody] WebsiteAccountRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (request.Page < 0 || request.Page > (int.MaxValue - PageSize) / PageSize)
        {
            return this.BadRequest(new { error = "request" });
        }

        if (string.IsNullOrWhiteSpace(request.LoginName) || request.LoginName.Length > 10
            || string.IsNullOrEmpty(request.Password) || request.Password.Length > 20
            || HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(request.Password, DeveloperHub.StateFile, out _))
        {
            return this.Unauthorized(new { error = "login" });
        }

        var cancellationToken = this.HttpContext.RequestAborted;
        var configuration = await configurations.GetOwnerUnlessSharedHostAsync(cancellationToken).ConfigureAwait(false);
        var shared = SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
        using var context = shared.CreateSharedPlayerContext(configuration);
        var offset = request.Page * PageSize;
        (Account? Account, IReadOnlyList<CashShopCoinGrant> Grants, IReadOnlyList<CashShopCoinGrant> Pending) snapshot;
        try
        {
            snapshot = await context.InReadSnapshotAsync(async () =>
            {
                var foundAccount = await context.GetAccountByLoginNameAsync(request.LoginName.Trim(), request.Password, cancellationToken).ConfigureAwait(false);
                if (foundAccount is null || foundAccount.IsBot || foundAccount.State is AccountState.Banned or AccountState.TemporarilyBanned)
                {
                    return (Account: (Account?)null, Grants: (IReadOnlyList<CashShopCoinGrant>)Array.Empty<CashShopCoinGrant>(), Pending: (IReadOnlyList<CashShopCoinGrant>)Array.Empty<CashShopCoinGrant>());
                }

                var accountId = foundAccount.GetId();
                var historyGrants = await context.GetCashShopCoinHistoryAsync(accountId, offset, PageSize + 1, cancellationToken).ConfigureAwait(false);
                var pending = await context.GetPendingCashShopCoinGrantsAsync(accountId, cancellationToken).ConfigureAwait(false);
                return (Account: foundAccount, Grants: historyGrants, Pending: pending);
            }, cancellationToken).ConfigureAwait(false);
        }
        catch (AccountLoginCaseConflictException ex)
        {
            return this.Conflict(new { error = "account_case_conflict", messageEn = ex.MessageEn, messageVi = ex.MessageVi });
        }

        if (snapshot.Account is not { } account)
        {
            return this.Unauthorized(new { error = "login" });
        }

        var grants = snapshot.Grants;
        var pendingGrants = snapshot.Pending;
        var wCoinC = SumBalanceWithPending(account.WCoinC, pendingGrants, CashShopCoinType.WCoinC);
        var wCoinP = SumBalanceWithPending(account.WCoinP, pendingGrants, CashShopCoinType.WCoinP);
        var goblinPoints = SumBalanceWithPending(account.GoblinPoints, pendingGrants, CashShopCoinType.GoblinPoints);
        var online = await loginServer.GetSnapshotAsync().ConfigureAwait(false);
        Account? realmAccount = account;
        if (configuration is not null && SharedPersistenceResolver.IsSeparateProvider(persistence, shared))
        {
            using var realmContext = persistence.CreateNewPlayerContext(configuration);
            realmAccount = await realmContext.GetAccountByLoginNameAsync(account.LoginName, cancellationToken).ConfigureAwait(false);
        }

        // The characters shown are the ones of this season; the shared account has others, or none.
        var presence = realmAccount is null
            ? (IReadOnlyDictionary<Guid, bool?>)new Dictionary<Guid, bool?>()
            : await WebsiteAccountPresence.ReadAsync(realmAccount, online, servers, logger, cancellationToken).ConfigureAwait(false);
        var vipConfig = await PlugInSettings.ReadActiveAsync<VipConfiguration>(persistence, typeof(VipPlugIn), cancellationToken).ConfigureAwait(false);
        var vipAllowed = !HNMO.GameLogic.PlugIns.ClassicRules.Active || vipConfig is { ClassicOptIn: true };
        var vipLevel = !vipAllowed || realmAccount is null ? 0 : (int)realmAccount.GetAccountAttributeValue(Stats.IsVip, DateTime.UtcNow);
        var vipTier = vipAllowed ? vipConfig?.Levels.FirstOrDefault(l => l.Id == vipLevel) : null;
        var (cashShopExists, cashShopStoredActive, _) = await PlugInSettings.ReadStoredAsync<CashShopSettings>(persistence, typeof(CashShopFeaturePlugIn), cancellationToken).ConfigureAwait(false);
        var cashShopInConfig = configuration?.PlugInConfigurations.FirstOrDefault(p => p.TypeId == typeof(CashShopFeaturePlugIn).GUID);
        var cashShopEnabled = (cashShopExists ? cashShopStoredActive : cashShopInConfig?.IsActive ?? false)
            && (HubFeatureGate.Default.IsFeatureAllowed("payments-vip:cashshop")
                || (CashShopFeaturePlugIn.IsClosing && (wCoinC > 0 || wCoinP > 0 || goblinPoints > 0)));
        var escrowConfig = await PlugInSettings.ReadActiveOrClosingAsync<EscrowConfiguration>(persistence, typeof(EscrowContractsPlugIn), null, cancellationToken).ConfigureAwait(false);
        var isClassic = HNMO.GameLogic.PlugIns.ClassicRules.Active;
        var escrowShown = (escrowConfig is not null && escrowConfig.IsActiveForRealm(isClassic) && !EscrowContractsPlugIn.IsClosing)
            || await this.HasEscrowAsync(account.LoginName, cancellationToken).ConfigureAwait(false);
        var giftCodesEnabled = await PlugInSettings.ReadActiveAsync<GiftCodesConfiguration>(persistence, typeof(GiftCodesPlugIn), cancellationToken).ConfigureAwait(false) is not null;
        var resetsEnabled = await PlugInSettings.ReadActiveAsync<ResetOptionsConfiguration>(persistence, typeof(ResetOptionsPlugIn), cancellationToken).ConfigureAwait(false) is not null;
        var accountSafetyEnabled = await PlugInSettings.ReadActiveAsync<AccountSafetyConfiguration>(persistence, typeof(AccountSafetyPlugIn), cancellationToken).ConfigureAwait(false) is not null;
        var (marketHistory, jewelBankHistory, giftCodeHistory, bankRequests) = await this.ReadEconomyHistoriesAsync(account.LoginName, cancellationToken).ConfigureAwait(false);
        return this.Ok(new
        {
            account.LoginName,
            accountOnline = online.ContainsKey(account.LoginName),
            balances = new { wCoinC, wCoinP, goblinPoints },
            vipLevel,
            vipEnabled = vipConfig is not null && vipConfig.IsActiveForRealm(isClassic),
            cashShopEnabled,
            topUpShown = !HubFeatureGate.Default.IsFeatureClosing("payments-vip:bank-topups"),
            escrowShown,
            giftCodesEnabled,
            resetsEnabled,
            accountSafetyEnabled,
            vipNameEn = vipTier?.NameEn ?? string.Empty,
            vipNameVi = vipTier?.NameVi ?? string.Empty,
            storedItems = realmAccount is null ? EmptyStoredItems() : StoredItemRows(realmAccount),
            characters = (realmAccount?.Characters ?? []).OrderBy(c => c.CharacterSlot).Select(c => new
            {
                c.Name,
                online = presence[c.GetId()],
                className = c.CharacterClass?.Name.ValueInNeutralLanguage ?? string.Empty,
                classNameVi = c.CharacterClass?.Name.GetTranslation(CultureInfo.GetCultureInfo("vi")) ?? string.Empty,
                level = (int)(c.Attributes.FirstOrDefault(a => a.Definition?.Id == Stats.Level.Id)?.Value ?? 0),
                resets = (int)(c.Attributes.FirstOrDefault(a => a.Definition?.Id == Stats.Resets.Id)?.Value ?? 0),
                map = c.CurrentMap?.Number,
            }).ToList(),
            history = grants.Take(PageSize).Select(g =>
            {
                var vip = VipWallet.ReadReceipt(g.Reason);
                var daily = VipDailyCoins.ReadReceipt(g.Reason);
                var removed = VipWallet.ReadRemovalReceipt(g.Reason);
                var mail = GiftBoxCollection.ReadReceipt(g);
                return new
                {
                    g.Id,
                    coinType = g.CoinType.ToString(),
                    g.Amount,
                    reason = vip is not null || daily is not null || removed is not null || mail is not null ? null : g.Reason,
                    purchase = CashShopPurchaseReceipt.Read(g.Reason),
                    balanceChange = CashShopBalanceReceipt.Read(g.Reason),
                    vipPurchase = vip is null ? null : new { vip.Intent.NameEn, vip.Intent.NameVi, vip.Intent.Plan.Days },
                    vipDaily = daily is null ? null : new { daily.NameEn, daily.NameVi },
                    vipRemoved = removed is not null,
                    giftBox = mail is null ? null : new { mail.TitleEn, mail.TitleVi },
                    createdAt = DateTime.SpecifyKind(g.CreatedAt, DateTimeKind.Utc),
                    pending = g.AppliedAt is null,
                };
            }).ToList(),
            page = request.Page,
            hasMore = grants.Count > PageSize,
            marketHistory,
            jewelBankHistory,
            giftCodeHistory,
            bankRequests,
        });
    }

    /// <summary>
    /// Gives a new account the welcome coins it missed when it was made. The player's password is checked here and the
    /// amount comes from the host's settings, so the website's key can't choose who gets coins, or how many.
    /// </summary>
    /// <param name="request">The player's credentials.</param>
    /// <returns>What the account has got, or 401 for a wrong login.</returns>
    [HttpPost("welcome-coins")]
    public async ValueTask<IActionResult> WelcomeCoinsAsync([FromBody] WebsiteAccountRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(request.LoginName) || request.LoginName.Length > 10
            || string.IsNullOrEmpty(request.Password) || request.Password.Length > 20
            || HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(request.Password, DeveloperHub.StateFile, out _))
        {
            return this.Unauthorized(new { error = "login" });
        }

        var cancellationToken = this.HttpContext.RequestAborted;
        var configuration = await configurations.GetOwnerUnlessSharedHostAsync(cancellationToken).ConfigureAwait(false);
        using var context = SharedPersistenceResolver.Resolve(persistence, sharedPersistence).CreateSharedPlayerContext(configuration);
        try
        {
            return await context.GetAccountByLoginNameAsync(request.LoginName.Trim(), request.Password, cancellationToken).ConfigureAwait(false) is { } account
                ? this.Ok(await WelcomeCoins.GiveMissedAsync(context, account, cancellationToken).ConfigureAwait(false))
                : this.Unauthorized(new { error = "login" });
        }
        catch (AccountLoginCaseConflictException ex)
        {
            return this.Conflict(new { error = "account_case_conflict", messageEn = ex.MessageEn, messageVi = ex.MessageVi });
        }
    }

    /// <summary>Changes an offline account's password while reserving it against concurrent game logins.</summary>
    /// <param name="request">The current credentials and the new password.</param>
    /// <returns>A secret-free success or refusal code for the bilingual website.</returns>
    [HttpPost("password")]
    public async ValueTask<IActionResult> ChangePasswordAsync([FromBody] WebsitePasswordChangeRequest request)
    {
        this.Response.Headers.CacheControl = "no-store";
        if (string.IsNullOrWhiteSpace(request.LoginName) || request.LoginName.Length > 10
            || string.IsNullOrEmpty(request.Password) || request.Password.Length > 20
            || HostVsPlayerAuthGuard.IsRejectedForPlayerLogin(request.Password, DeveloperHub.StateFile, out _))
        {
            return this.Unauthorized(new { error = "login" });
        }

        if (request.NewPassword is not { Length: >= 3 and <= 20 } nextPassword || nextPassword.Any(c => c is < ' ' or > '~'))
        {
            return this.BadRequest(new { error = "password" });
        }

        // Keep persistence work well inside the login server's five-minute reservation lease.
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(this.HttpContext.RequestAborted);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        var cancellationToken = timeout.Token;
        var configuration = await configurations.GetOwnerUnlessSharedHostAsync(cancellationToken).ConfigureAwait(false);
        var shared = SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
        using var authentication = shared.CreateSharedPlayerContext(configuration);
        Account? account;
        try
        {
            account = await authentication.GetAccountByLoginNameAsync(request.LoginName.Trim(), request.Password, cancellationToken).ConfigureAwait(false);
        }
        catch (AccountLoginCaseConflictException ex)
        {
            return this.Conflict(new { error = "account_case_conflict", messageEn = ex.MessageEn, messageVi = ex.MessageVi });
        }

        if (account is null || account.IsBot || account.State is AccountState.Banned or AccountState.TemporarilyBanned)
        {
            return this.Unauthorized(new { error = "login" });
        }

        var reservation = RandomNumberGenerator.GetInt32(byte.MaxValue + 1, int.MaxValue);
        if (!await loginServer.TryReserveAccountAsync(account.LoginName, reservation).ConfigureAwait(false))
        {
            return this.Conflict(new { error = "online" });
        }

        try
        {
            return await this.WritePasswordAsync(configuration, account.LoginName, request.Password, nextPassword, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            await loginServer.ReleaseAccountReservationAsync(account.LoginName, reservation).ConfigureAwait(false);
        }
    }

    private async ValueTask<IActionResult> WritePasswordAsync(GameConfiguration? configuration, string loginName, string password, string nextPassword, CancellationToken cancellationToken)
    {
        var shared = SharedPersistenceResolver.Resolve(persistence, sharedPersistence);
        using var context = shared.CreateSharedPlayerContext(configuration);

        // Re-read and authenticate under the reservation: an earlier password change must invalidate old credentials.
        var account = await context.GetAccountByLoginNameAsync(loginName, password, cancellationToken).ConfigureAwait(false);
        if (account is null || account.IsBot || account.State is AccountState.Banned or AccountState.TemporarilyBanned)
        {
            return this.Unauthorized(new { error = "login" });
        }

        account.PasswordHash = BCrypt.Net.BCrypt.HashPassword(nextPassword);
        if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
        {
            return this.StatusCode(StatusCodes.Status500InternalServerError, new { error = "server" });
        }

        await SharedPersistenceResolver.SyncMirrorIfPresentAsync(
            persistence,
            shared,
            configuration,
            account.LoginName,
            shadow => shadow.PasswordHash = account.PasswordHash,
            cancellationToken).ConfigureAwait(false);

        logger.LogInformation("The account {LoginName} changed its password on the website.", account.LoginName);
        return this.Ok(new { changed = true });
    }
    internal static object StoredItemRows(Account account)
    {
        var vietnamese = CultureInfo.GetCultureInfo("vi");
        var bagItems = account.Characters.OrderBy(character => character.CharacterSlot)
            .SelectMany(character => (character.Inventory?.Items ?? []).OrderBy(item => item.ItemSlot)
                .Select(item => (Character: (string?)character.Name, Item: item)));
        var vaultItems = (account.Vault?.Items ?? []).OrderBy(item => item.ItemSlot)
            .Select(item => (Character: (string?)null, Item: item));

        object Storage(IEnumerable<(string? Character, Item Item)> source)
        {
            var rows = source.Where(row => row.Item.Definition is not null).Take(StoragePreviewSize + 1).ToArray();
            return new
            {
                truncated = rows.Length > StoragePreviewSize,
                items = rows.Take(StoragePreviewSize).Select(row => new
                {
                    row.Character,
                    slot = row.Item.ItemSlot,
                    level = row.Item.Level,
                    name = row.Item.Definition!.Name.ValueInNeutralLanguage,
                    nameVi = row.Item.Definition!.Name.GetTranslation(vietnamese),
                    serial = row.Item.Serial is { } serial && serial != Guid.Empty ? serial.ToString("N") : null,
                }).ToArray(),
            };
        }

        return new { inventory = Storage(bagItems), vault = Storage(vaultItems) };
    }

    private static object EmptyStoredItems() => new
    {
        inventory = new { truncated = false, items = Array.Empty<object>() },
        vault = new { truncated = false, items = Array.Empty<object>() },
    };

    private static int SumBalanceWithPending(int baseBalance, IReadOnlyList<CashShopCoinGrant> pending, CashShopCoinType coinType)
    {
        var total = (long)baseBalance + pending.Where(g => g.CoinType == coinType).Sum(g => (long)g.Amount);
        return (int)Math.Clamp(total, 0L, int.MaxValue);
    }

    private static string? ResolveExistingStorePath(string? fileName)
    {
        var resolved = string.IsNullOrWhiteSpace(fileName) ? null : HnmoStateStore.ResolveStateFilePath(fileName);
        return resolved is not null && System.IO.File.Exists(resolved) ? resolved : null;
    }

    private static string? ResolveExistingGiftCodeStorePath(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return null;
        }

        var full = Path.GetFullPath(fileName.Trim(), AppContext.BaseDirectory);
        var resolved = HnmoStateStore.ResolveStateFilePath(full);
        return resolved is not null && System.IO.File.Exists(resolved) ? resolved : null;
    }

    /// <summary>Whether the account still has something in escrow; in doubt yes, so nobody loses the way to it.</summary>
    private async Task<bool> HasEscrowAsync(string loginName, CancellationToken cancellationToken)
    {
        try
        {
            var settings = await PlugInSettings.ReadActiveOrClosingAsync(persistence, typeof(EscrowContractsPlugIn), () => new EscrowConfiguration(), cancellationToken).ConfigureAwait(false);
            return settings is not null
                && EscrowContractsPlugIn.HasSomethingFor(EscrowStore.Open(settings.FileName), loginName, DateTime.UtcNow);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not read the escrow of an account for its overview.");
            return true;
        }
    }

    private async Task<(IReadOnlyList<object> Market, IReadOnlyList<object> JewelBank, IReadOnlyList<object> GiftCodes, IReadOnlyList<object> BankRequests)> ReadEconomyHistoriesAsync(
        string loginName,
        CancellationToken cancellationToken)
    {
        IReadOnlyList<object> marketHistory = [];
        try
        {
            var mktCfg = await PlugInSettings.ReadActiveOrClosingAsync<MarketConfiguration>(persistence, typeof(MarketPlugIn), () => new MarketConfiguration(), cancellationToken).ConfigureAwait(false);
            if (mktCfg is { AllowWebsite: true } && ResolveExistingStorePath(mktCfg.FileName) is { } mktPath)
            {
                marketHistory = MarketStateWriter.ProjectHistory(new MarketEngine(mktCfg, MarketStore.Open(mktPath), enabled: true), loginName);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not project Item Market history for account overview.");
        }

        IReadOnlyList<object> jewelBankHistory = [];
        try
        {
            var jbCfg = await PlugInSettings.ReadActiveAsync<JewelBankConfiguration>(persistence, typeof(JewelBankPlugIn), () => new JewelBankConfiguration(), cancellationToken).ConfigureAwait(false);
            if (jbCfg is { AllowWebsite: true } && ResolveExistingStorePath(jbCfg.FileName) is { } jbPath)
            {
                jewelBankHistory = JewelBankStateWriter.ProjectHistory(new JewelBankEngine(jbCfg, JewelBankStore.Open(jbPath), enabled: true), loginName);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not project Jewel Bank history for account overview.");
        }

        IReadOnlyList<object> giftCodeHistory = [];
        try
        {
            var gcCfg = await PlugInSettings.ReadActiveAsync<GiftCodesConfiguration>(persistence, typeof(GiftCodesPlugIn), () => new GiftCodesConfiguration(), cancellationToken).ConfigureAwait(false);
            if (gcCfg is { AllowWebsite: true } && ResolveExistingGiftCodeStorePath(gcCfg.FileName) is { } gcPath)
            {
                giftCodeHistory = GiftCodeStateWriter.ProjectHistory(new GiftCodeEngine(gcCfg, GiftCodeStore.Open(gcPath)), loginName);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not project Gift Code history for account overview.");
        }

        IReadOnlyList<object> bankRequests = [];
        try
        {
            var sharedPath = HnmoStateStore.ResolveSharedStateFilePath(HnmoStateStore.StateFileName);
            if (HNMO.Interfaces.HnmoStateOwnership.IsNextToSharedHost
                    ? System.IO.File.Exists(sharedPath)
                    : ResolveExistingStorePath(HnmoStateStore.StateFileName) is not null)
            {
                bankRequests = BankTopUpPendingStore.Open()
                    .All()
                    .Where(p => string.Equals(p.Login, loginName, StringComparison.OrdinalIgnoreCase))
                    .Take(25)
                    .Select(p => (object)new
                    {
                        p.Id,
                        p.Code,
                        p.AmountVnd,
                        p.Coins,
                        status = p.Status.ToString(),
                        createdUtc = DateTime.SpecifyKind(p.CreatedUtc, DateTimeKind.Utc),
                        expiresUtc = DateTime.SpecifyKind(p.ExpiresUtc, DateTimeKind.Utc),
                        doneUtc = p.DoneUtc.HasValue ? DateTime.SpecifyKind(p.DoneUtc.Value, DateTimeKind.Utc) : (DateTime?)null,
                    })
                    .ToList();
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Could not project BankTopUpPending history for account overview.");
        }

        return (marketHistory, jewelBankHistory, giftCodeHistory, bankRequests);
    }
}
