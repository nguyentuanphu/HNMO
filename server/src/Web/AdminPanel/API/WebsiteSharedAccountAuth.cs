// <copyright file="WebsiteSharedAccountAuth.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Web.AdminPanel.API;

using System.Diagnostics.CodeAnalysis;
using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;
using HNMO.GameLogic.CashShop;
using HNMO.GameLogic.Seasons;
using HNMO.Persistence;

/// <summary>
/// Centralizes website account authentication against the canonical shared account store (<c>hnmo</c>) so password resets,
/// sign-ups, and bans performed when Season 6.3 or Season 9 is solo apply consistently to every website feature controller.
/// </summary>
internal static class WebsiteSharedAccountAuth
{
    /// <summary>
    /// Authenticates an offline or read-only request using credentials stored in the canonical shared database and returns
    /// the local <paramref name="realmContext"/> <see cref="Account"/> (mirroring a shadow row on demand if needed).
    /// </summary>
    internal static async ValueTask<Account?> AuthenticateRealmAccountAsync(
        IPersistenceContextProvider persistence,
        ISharedPersistenceContextProvider? explicitShared,
        IPlayerContext realmContext,
        GameConfiguration configuration,
        string? loginName,
        string? password,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrEmpty(password) || loginName.Length > 10 || password.Length > 20)
        {
            return null;
        }

        var trimmedLogin = loginName.Trim();
        var shared = SharedPersistenceResolver.Resolve(persistence, explicitShared);
        if (!SharedPersistenceResolver.IsSeparateProvider(persistence, shared))
        {
            var local = await realmContext.GetAccountByLoginNameAsync(trimmedLogin, password, cancellationToken).ConfigureAwait(false);
            return IsUsableAccount(local) ? local : null;
        }

        Account? sharedAccount;
        using (var sharedContext = shared.CreateSharedPlayerContext(configuration))
        {
            sharedAccount = await sharedContext.GetAccountByLoginNameAsync(trimmedLogin, password, cancellationToken).ConfigureAwait(false);
        }

        if (!IsUsableAccount(sharedAccount))
        {
            return null;
        }

        var realmAccount = await realmContext.GetAccountByLoginNameAsync(sharedAccount.LoginName, cancellationToken).ConfigureAwait(false);
        if (realmAccount is null)
        {
            realmAccount = realmContext.CreateNew<Account>();
            realmAccount.LoginName = sharedAccount.LoginName;
            realmAccount.RegistrationDate = sharedAccount.RegistrationDate == default ? DateTime.UtcNow : sharedAccount.RegistrationDate;
            realmAccount.Vault = realmContext.CreateNew<ItemStorage>();
            CopySharedFields(sharedAccount, realmAccount);
            await realmContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            return realmAccount;
        }

        if (SyncSharedFieldsIfNeeded(sharedAccount, realmAccount))
        {
            await realmContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        return realmAccount;
    }

    /// <summary>
    /// Authenticates a read-only request (such as Live Character View) against the canonical shared/local account store
    /// without creating shadow realm accounts or writing synchronized fields back to persistence.
    /// </summary>
    internal static async ValueTask<Account?> AuthenticateAccountReadOnlyAsync(
        IPersistenceContextProvider persistence,
        ISharedPersistenceContextProvider? explicitShared,
        GameConfiguration configuration,
        string? loginName,
        string? password,
        CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(loginName) || string.IsNullOrEmpty(password) || loginName.Length > 10 || password.Length > 20)
        {
            return null;
        }

        var trimmedLogin = loginName.Trim();
        var shared = SharedPersistenceResolver.Resolve(persistence, explicitShared);
        using var accountContext = shared.CreateSharedPlayerContext(configuration);
        var account = await accountContext.GetAccountByLoginNameAsync(trimmedLogin, password, cancellationToken).ConfigureAwait(false);
        return IsUsableAccount(account) ? account : null;
    }

    /// <summary>
    /// Applies any pending shared coin grants and synchronizes a local balance delta back to the shared account store.
    /// </summary>
    internal static async ValueTask ApplyPendingSharedCoinsToRealmAsync(
        IPersistenceContextProvider persistence,
        ISharedPersistenceContextProvider? explicitShared,
        GameConfiguration configuration,
        Account realmAccount,
        DateTime nowUtc,
        CancellationToken cancellationToken,
        IPlayerContext? realmContext = null)
    {
        var shared = SharedPersistenceResolver.Resolve(persistence, explicitShared);
        if (!SharedPersistenceResolver.IsSeparateProvider(persistence, shared))
        {
            return;
        }

        using var ownedReconcile = realmContext is null ? persistence.CreateNewPlayerContext(configuration) : null;
        var effectiveRealmContext = realmContext ?? ownedReconcile!;
        await SeasonSharedAccounts.ReconcilePendingDailyGrantsAsync(
            SharedAccountStore.Current,
            shared,
            configuration,
            effectiveRealmContext,
            realmAccount,
            nowUtc,
            cancellationToken).ConfigureAwait(false);

        if (SharedAccountStore.Current is { } store
            && await store.ApplyPendingGrantsAsync(realmAccount.LoginName, nowUtc, cancellationToken).ConfigureAwait(false) is { AppliedCount: > 0 } storeResult)
        {
            storeResult.Balances.ApplyTo(realmAccount);
            return;
        }

        using var sharedContext = shared.CreateSharedPlayerContext(configuration);
        if (await SharedPersistenceResolver.ApplyPendingGrantsInContextAsync(sharedContext, realmAccount.LoginName, nowUtc, cancellationToken).ConfigureAwait(false) is { } applied)
        {
            applied.Balances.ApplyTo(realmAccount);
        }
    }

    /// <summary>
    /// Applies a coin balance change (e.g. offline VIP purchase or daily bonus) to the canonical shared database.
    /// </summary>
    internal static async ValueTask<bool> ApplySharedCoinDeltaAsync(
        IPersistenceContextProvider persistence,
        ISharedPersistenceContextProvider? explicitShared,
        GameConfiguration configuration,
        string loginName,
        CoinBalances delta,
        CancellationToken cancellationToken)
    {
        if (delta.IsZero)
        {
            return true;
        }

        if (SharedAccountStore.Current is { } store)
        {
            return await store.AddCoinsAsync(loginName, delta, cancellationToken).ConfigureAwait(false) is not null;
        }

        var shared = SharedPersistenceResolver.Resolve(persistence, explicitShared);
        if (!SharedPersistenceResolver.IsSeparateProvider(persistence, shared))
        {
            return true;
        }

        using var sharedContext = shared.CreateSharedPlayerContext(configuration);
        if (await sharedContext.GetAccountIdByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false) is not { } accountId)
        {
            return false;
        }

        return await sharedContext.TryAdjustAccountCoinsAsync(
            accountId,
            delta.WCoinC,
            delta.WCoinP,
            delta.GoblinPoints,
            cancellationToken).ConfigureAwait(false) is not null;
    }

    /// <summary>Checks whether an account entity is active (non-null, non-bot, and not banned).</summary>
    internal static bool IsUsableAccount([NotNullWhen(true)] Account? account)
        => account is { IsBot: false } && account.State is not (AccountState.Banned or AccountState.TemporarilyBanned);

    private static void CopySharedFields(Account source, Account target)
    {
        target.PasswordHash = source.PasswordHash;
        target.SecurityCode = source.SecurityCode;
        target.EMail = source.EMail;
        target.State = source.State;
        target.LanguageIsoCode = source.LanguageIsoCode;
        target.ChatBanUntil = source.ChatBanUntil;
        target.WCoinC = source.WCoinC;
        target.WCoinP = source.WCoinP;
        target.GoblinPoints = source.GoblinPoints;
    }

    private static bool SyncSharedFieldsIfNeeded(Account source, Account target)
    {
        var changed = false;
        if (!string.Equals(target.PasswordHash, source.PasswordHash, StringComparison.Ordinal))
        {
            target.PasswordHash = source.PasswordHash;
            changed = true;
        }

        if (!string.Equals(target.SecurityCode, source.SecurityCode, StringComparison.Ordinal))
        {
            target.SecurityCode = source.SecurityCode;
            changed = true;
        }

        if (!string.Equals(target.EMail, source.EMail, StringComparison.Ordinal))
        {
            target.EMail = source.EMail;
            changed = true;
        }

        if (target.State != source.State)
        {
            target.State = source.State;
            changed = true;
        }

        if (!string.Equals(target.LanguageIsoCode, source.LanguageIsoCode, StringComparison.Ordinal))
        {
            target.LanguageIsoCode = source.LanguageIsoCode;
            changed = true;
        }

        if (target.ChatBanUntil != source.ChatBanUntil)
        {
            target.ChatBanUntil = source.ChatBanUntil;
            changed = true;
        }

        if (target.WCoinC != source.WCoinC)
        {
            target.WCoinC = source.WCoinC;
            changed = true;
        }

        if (target.WCoinP != source.WCoinP)
        {
            target.WCoinP = source.WCoinP;
            changed = true;
        }

        if (target.GoblinPoints != source.GoblinPoints)
        {
            target.GoblinPoints = source.GoblinPoints;
            changed = true;
        }

        return changed;
    }
}
