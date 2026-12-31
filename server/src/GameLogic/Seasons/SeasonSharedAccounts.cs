// <copyright file="SeasonSharedAccounts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

using System.Collections.Concurrent;
using System.Threading;
using HNMO.GameLogic.PlugIns.Vip;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Outcome of verifying and mirroring an account against the shared database.</summary>
public enum SharedAccountMirrorStatus
{
    /// <summary>No secondary-realm shared check was needed (primary Season 6.3 or plain unit test).</summary>
    NotApplicable = 0,

    /// <summary>Shared account was verified and mirrored cleanly into the local realm context.</summary>
    Mirrored = 1,

    /// <summary>Shared database answered cleanly, but no matching account exists in the shared database.</summary>
    AccountMissing = 2,

    /// <summary>Shared database could not be reached or read cleanly (fail closed).</summary>
    Unavailable = 3,

    /// <summary>Local realm database copy failed to save after reading the shared account (fail closed).</summary>
    SaveFailed = 4,
}

/// <summary>
/// Shared accounts and coins in a Season 9 program (owner's decision, 2026-11-19): one sign-up plays both seasons and
/// coins work in either. The shared (Season 6.3) database owns the logins and the coins:
/// <list type="bullet">
/// <item>at login, the account's login, state and coins are copied into this season's database (made there on its
/// first login), so the normal login checks the shared password;</item>
/// <item>at every progress save, what this season changed in the coins is added to the shared balances in one step,
/// and the account takes the shared balances back (with any top-up made on the website meanwhile).</item>
/// </list>
/// Characters, vaults and items stay in the season's own database. Without a store (Season 6.3) nothing happens.
/// </summary>
public static class SeasonSharedAccounts
{
    /// <summary>The shared balances each account had when this season last took them, by login name.</summary>
    private static readonly ConcurrentDictionary<string, CoinBalances> Baselines = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Serializes coin syncs per login name so concurrent saves cannot double-apply an in-flight delta.</summary>
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> SyncLocks = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Copies a shared account into this season's database before the login checks it.
    /// </summary>
    /// <param name="store">The shared store, or <c>null</c> (Season 6.3).</param>
    /// <param name="createContext">Makes a player context of this season's database.</param>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if a shared account was copied.</returns>
    public static async ValueTask<bool> MirrorAsync(ISharedAccountStore? store, Func<IPlayerContext> createContext, string loginName, CancellationToken cancellationToken = default)
        => await MirrorDetailedAsync(store, createContext, loginName, cancellationToken).ConfigureAwait(false) == SharedAccountMirrorStatus.Mirrored;

    /// <summary>
    /// Verifies and mirrors a shared account into this season's database, distinguishing shared DB unavailability,
    /// missing shared account, and local save failures so logins can fail closed cleanly.
    /// </summary>
    /// <param name="store">The shared store, or <c>null</c> (Season 6.3).</param>
    /// <param name="createContext">Makes a player context of this season's database.</param>
    /// <param name="loginName">The login name.</param>
    /// <param name="takeCoins">
    /// <c>false</c> before the password is checked: the coins and their baseline of an account which is there already stay
    /// as they are, because a session of this account may be running; see <see cref="TakeSharedCoinsAsync"/>.
    /// </param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The verification and mirror status.</returns>
    public static async ValueTask<SharedAccountMirrorStatus> MirrorDetailedAsync(
        ISharedAccountStore? store,
        Func<IPlayerContext> createContext,
        string loginName,
        CancellationToken cancellationToken = default,
        bool takeCoins = true)
    {
        if (store is null)
        {
            if (HNMO.Interfaces.HnmoSeasonInstance.UsesSeparateSharedDatabase())
            {
                SharedAccountHealth.RecordOutage();
                return SharedAccountMirrorStatus.Unavailable;
            }

            return SharedAccountMirrorStatus.NotApplicable;
        }

        if (string.IsNullOrWhiteSpace(loginName))
        {
            return SharedAccountMirrorStatus.AccountMissing;
        }

        SharedAccount? shared;
        try
        {
            if (SharedAccountHealth.IsCaseConflictLogin(loginName))
            {
                throw new AccountLoginCaseConflictException(loginName.Trim());
            }

            if (store is ICoordinatedSharedCoinStore coordinated)
            {
                await SharedCoinCoordinator.RecoverAsync(coordinated, createContext, SharedCoinRealm.Current, cancellationToken: cancellationToken).ConfigureAwait(false);
            }

            shared = await store.FindAsync(loginName.Trim(), cancellationToken).ConfigureAwait(false);
            SharedAccountHealth.RecordSuccess();
        }
        catch (AccountLoginCaseConflictException)
        {
            throw;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            SharedAccountHealth.RecordOutage(ex);
            return SharedAccountMirrorStatus.Unavailable;
        }

        if (shared is null)
        {
            return SharedAccountMirrorStatus.AccountMissing;
        }

        try
        {
            using var context = createContext();
            var account = await context.GetAccountByLoginNameAsync(shared.LoginName).ConfigureAwait(false);
            if (account is null)
            {
                account = context.CreateNew<Account>();
                account.LoginName = shared.LoginName;
                account.Vault = context.CreateNew<ItemStorage>(); // each season has its own vault (owner's decision)
                account.RegistrationDate = DateTime.UtcNow;
                takeCoins = true;
            }

            account.PasswordHash = shared.PasswordHash;
            account.SecurityCode = shared.SecurityCode;
            account.EMail = shared.EMail;
            account.State = shared.State;
            account.LanguageIsoCode = shared.LanguageIsoCode ?? account.LanguageIsoCode;
            account.ChatBanUntil = shared.ChatBanUntil;
            if (takeCoins)
            {
                shared.Coins.ApplyTo(account);
            }

            if (!await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
            {
                SharedAccountHealth.RecordOutage(new InvalidOperationException("Failed to save mirrored shared account into realm database."));
                return SharedAccountMirrorStatus.SaveFailed;
            }

            if (takeCoins)
            {
                Baselines[shared.LoginName] = shared.Coins;
            }

            return SharedAccountMirrorStatus.Mirrored;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex)
        {
            SharedAccountHealth.RecordOutage(ex);
            return SharedAccountMirrorStatus.SaveFailed;
        }
    }

    /// <summary>
    /// Takes the shared coin balances over into the account of a player who just logged in. Only the session which holds
    /// the account may do that: the balances and their baseline belong together, and an older session (also an offline
    /// one) has saved its own changes by then.
    /// </summary>
    /// <param name="store">The shared store.</param>
    /// <param name="account">The loaded account of the player.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public static async ValueTask TakeSharedCoinsAsync(ISharedAccountStore store, Account account, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(account);
        var syncLock = SyncLocks.GetOrAdd(account.LoginName, static _ => new SemaphoreSlim(1, 1));
        await syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var shared = await store.FindAsync(account.LoginName, cancellationToken).ConfigureAwait(false)
                ?? throw new InvalidOperationException("The shared account isn't there anymore.");
            shared.Coins.ApplyTo(account);
            Baselines[account.LoginName] = shared.Coins;
        }
        finally
        {
            syncLock.Release();
        }
    }

    /// <summary>
    /// Writes a change of the fields which the shared database owns (state, chat ban, password …) there as well. The next
    /// login copies them back into this season's database.
    /// </summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="configuration">The game configuration.</param>
    /// <param name="change">The change.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c> if the shared database doesn't have the account or didn't save it; <c>true</c> also without another database (Season 6.3).</returns>
    public static async ValueTask<bool> ChangeSharedAccountAsync(string loginName, GameConfiguration? configuration, Action<Account> change, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(change);
        if (SharedAccountStore.Current is not ISharedPersistenceContextProvider { IsSeparateDatabase: true } provider)
        {
            return true;
        }

        using var context = provider.CreateSharedPlayerContext(configuration);
        if (await context.GetAccountByLoginNameAsync(loginName, cancellationToken).ConfigureAwait(false) is not { } account)
        {
            return false;
        }

        change(account);
        return !context.HasChanges || await context.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Like <see cref="ChangeSharedAccountAsync"/> for the account of a player in the game. A failure is logged.
    /// </summary>
    /// <param name="player">The player.</param>
    /// <param name="change">The change.</param>
    /// <returns><c>true</c>, if the next login keeps the change.</returns>
    public static async ValueTask<bool> TryChangeSharedAccountAsync(Player player, Action<Account> change)
    {
        if (SharedAccountStore.Current is not ISharedPersistenceContextProvider { IsSeparateDatabase: true })
        {
            return true;
        }

        if (player.Account?.LoginName is not { } loginName)
        {
            return false;
        }

        try
        {
            if (await ChangeSharedAccountAsync(loginName, player.GameContext.Configuration, change).ConfigureAwait(false))
            {
                return true;
            }

            player.Logger.LogError("The change of account {Account} could not be saved in the shared account list.", loginName);
        }
        catch (Exception ex)
        {
            player.Logger.LogError(ex, "The change of account {Account} could not be saved in the shared account list.", loginName);
        }

        return false;
    }

    /// <summary>
    /// Adds this season's coin changes to the shared balances and takes the shared balances back into the account.
    /// Called while the player's progress is saved; a failure leaves the change for the next save.
    /// </summary>
    /// <param name="store">The shared store, or <c>null</c> (Season 6.3).</param>
    /// <param name="account">The account of the player being saved.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if the shared balances were updated.</returns>
    public static async ValueTask<bool> SyncCoinsAsync(ISharedAccountStore? store, Account? account, CancellationToken cancellationToken = default)
        => await TrySyncCoinsAsync(store, account, cancellationToken).ConfigureAwait(false) is not null;

    /// <summary>
    /// Like <see cref="SyncCoinsAsync"/>, but returns what the sync did, so a caller whose own save fails afterwards can
    /// take it back with <see cref="UndoCoinSyncAsync"/> (the shared store must not keep a fee whose benefit was not saved).
    /// </summary>
    /// <param name="store">The shared store, or <c>null</c> (Season 6.3).</param>
    /// <param name="account">The account of the player being saved.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The receipt, or <c>null</c> if the shared balances were not updated.</returns>
    public static async ValueTask<CoinSyncReceipt?> TrySyncCoinsAsync(ISharedAccountStore? store, Account? account, CancellationToken cancellationToken = default)
    {
        if (store is null || account is null || account.IsBot || account.IsTemplate || string.IsNullOrEmpty(account.LoginName))
        {
            return null;
        }

        var syncLock = SyncLocks.GetOrAdd(account.LoginName, static _ => new SemaphoreSlim(1, 1));
        await syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var snapshot = CoinBalances.Of(account);
            var baseline = Baselines.TryGetValue(account.LoginName, out var known) ? known : snapshot;
            var delta = snapshot - baseline;
            var result = await store.AddCoinsAndReportAsync(account.LoginName, delta, cancellationToken).ConfigureAwait(false);
            if (result is not { } change)
            {
                return null;
            }

            var shared = change.After;

            // A balance kept at zero takes less than asked: the receipt holds what the shared store really took, so an
            // undo gives back no more than that.
            var applied = change.After - change.Before;

            var inFlightDelta = CoinBalances.Of(account) - snapshot;
            new CoinBalances(
                shared.WCoinC + inFlightDelta.WCoinC,
                shared.WCoinP + inFlightDelta.WCoinP,
                shared.GoblinPoints + inFlightDelta.GoblinPoints).ApplyTo(account);
            Baselines[account.LoginName] = shared;
            return new CoinSyncReceipt(account.LoginName, applied, baseline, shared - snapshot);
        }
        finally
        {
            syncLock.Release();
        }
    }

    /// <summary>
    /// Takes back a sync whose caller could not save its own progress: the change goes out of the shared store again, the
    /// account loses what the sync took over from the shared balances, and the baseline goes back, so the next sync sends
    /// the change again (once).
    /// </summary>
    /// <param name="store">The shared store.</param>
    /// <param name="account">The account that was synced.</param>
    /// <param name="receipt">What the sync did.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public static async ValueTask UndoCoinSyncAsync(ISharedAccountStore store, Account account, CoinSyncReceipt receipt, CancellationToken cancellationToken = default)
    {
        var syncLock = SyncLocks.GetOrAdd(receipt.LoginName, static _ => new SemaphoreSlim(1, 1));
        await syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (receipt.Delta != default)
            {
                var back = new CoinBalances(-receipt.Delta.WCoinC, -receipt.Delta.WCoinP, -receipt.Delta.GoblinPoints);
                if (await store.AddCoinsAsync(receipt.LoginName, back, cancellationToken).ConfigureAwait(false) is null)
                {
                    return;
                }
            }

            (CoinBalances.Of(account) - receipt.Shift).ApplyTo(account);
            Baselines[receipt.LoginName] = receipt.PreviousBaseline;
        }
        finally
        {
            syncLock.Release();
        }
    }

    /// <summary>
    /// Saves the player's pending changes and synchronizes any net coin delta with the canonical database via
    /// two-phase coordination (<see cref="SharedCoinCoordinator"/>). When no coin delta occurred, saves locally.
    /// Any fee that exceeds the canonical shared balance is refused in full without committing local changes.
    /// </summary>
    /// <param name="store">Coordinated canonical coin store.</param>
    /// <param name="player">Player holding the persistence lock.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns><c>true</c> if the save succeeded; <c>false</c> if refused (also when the player's saves are off).</returns>
    internal static async ValueTask<bool> SaveWithCoordinatedCoinsAsync(
        ICoordinatedSharedCoinStore store,
        Player player,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(player);

        // A commit of this player lost its answer (Player.DisconnectWithoutSave): nothing of the context is written, and no
        // coin change goes to the shared store either.
        if (player.SavesDisabled || player.PersistenceContext is ISaveBlockingContext { SavesBlocked: true })
        {
            return false;
        }

        var account = player.Account;
        if (account is null || account.IsBot || account.IsTemplate || string.IsNullOrEmpty(account.LoginName))
        {
            return await player.PersistenceContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
        }

        var syncLock = SyncLocks.GetOrAdd(account.LoginName, static _ => new SemaphoreSlim(1, 1));
        await syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var snapshot = CoinBalances.Of(account);
            var baseline = Baselines.TryGetValue(account.LoginName, out var known) ? known : snapshot;
            var delta = snapshot - baseline;
            if (delta.IsZero)
            {
                return await player.PersistenceContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            var operationId = Guid.NewGuid();
            var payload = $"{SharedCoinRealm.Current}|{account.LoginName}|{operationId:N}|{delta.WCoinC},{delta.WCoinP},{delta.GoblinPoints}";
            var result = await SharedCoinCoordinator.ExecuteAsync(
                store,
                player.PersistenceContext,
                () => player.GameContext.PersistenceContextProvider.CreateNewPlayerContext(player.GameContext.Configuration),
                account,
                operationId,
                delta,
                "shared-coin-sync",
                "game",
                AssetOperationCommitter.PayloadHash(payload),
                SharedCoinRealm.Current,
                player.Logger,
                cancellationToken: cancellationToken).ConfigureAwait(false);

            if (result.Outcome == SharedCoinCommitOutcome.Uncertain)
            {
                player.DisconnectWithoutSave(account.GetId(), operationId);
                return false;
            }

            if (result.Outcome is SharedCoinCommitOutcome.Refused or SharedCoinCommitOutcome.Conflict)
            {
                return false;
            }

            Baselines[account.LoginName] = result.After;
            return true;
        }
        finally
        {
            syncLock.Release();
        }
    }

    /// <summary>Forgets what was taken (tests).</summary>
    internal static void Reset() => Baselines.Clear();

    /// <summary>
    /// Applies pending cash-shop coin grants recorded in the canonical shared database for a secondary realm
    /// player and advances the player's coin sync baseline so subsequent realm saves do not double-count them.
    /// </summary>
    /// <param name="store">The shared account store.</param>
    /// <param name="player">The live player holding the account.</param>
    /// <param name="nowUtc">The current UTC timestamp.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Number of shared grants settled.</returns>
    public static ValueTask<int> ApplyPendingGrantsAsync(
        ISharedAccountStore? store,
        Player player,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
        => ApplyPendingGrantsAsync(store, player, nowUtc, reconcileLocalDaily: true, cancellationToken);

    internal static async ValueTask<int> ApplyPendingGrantsAsync(
        ISharedAccountStore? store,
        Player player,
        DateTime nowUtc,
        bool reconcileLocalDaily,
        CancellationToken cancellationToken = default)
    {
        if (store is null || player.Account is not { } account || account.IsBot || account.IsTemplate || string.IsNullOrEmpty(account.LoginName))
        {
            return 0;
        }

        var syncLock = SyncLocks.GetOrAdd(account.LoginName, static _ => new SemaphoreSlim(1, 1));
        await syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var reconciled = 0;
            if (reconcileLocalDaily && !player.SavesDisabled)
            {
                var pending = await player.PersistenceContext.GetPendingCashShopCoinGrantsAsync(account.GetId(), cancellationToken).ConfigureAwait(false);
                var (dailyApplied, settledAny, latestBalances) = await ReconcilePendingDailyGrantRowsLockedAsync(
                    store,
                    null,
                    player.GameContext.Configuration,
                    pending,
                    account,
                    nowUtc,
                    cancellationToken).ConfigureAwait(false);
                if (settledAny)
                {
                    if (latestBalances is { } canonicalBalances)
                    {
                        canonicalBalances.ApplyTo(account);
                        Baselines[account.LoginName] = canonicalBalances;
                    }

                    if (await player.SaveOwnContextAsync(cancellationToken).ConfigureAwait(false))
                    {
                        reconciled = dailyApplied;
                    }
                }
            }

            var result = await store.ApplyPendingGrantsAsync(account.LoginName, nowUtc, cancellationToken).ConfigureAwait(false);
            if (result is null && CreateSharedPlayerContext(store, null, player.GameContext.Configuration) is { } sharedCtx)
            {
                using (sharedCtx)
                {
                    result = await SharedPersistenceResolver.ApplyPendingGrantsInContextAsync(sharedCtx, account.LoginName, nowUtc, cancellationToken).ConfigureAwait(false);
                }
            }

            if (result is not { AppliedCount: > 0 } settled)
            {
                return reconciled;
            }

            var baseline = Baselines.TryGetValue(account.LoginName, out var known) ? known : CoinBalances.Of(account);
            var inFlightDelta = CoinBalances.Of(account) - baseline;
            new CoinBalances(
                Math.Max(0, settled.Balances.WCoinC + inFlightDelta.WCoinC),
                Math.Max(0, settled.Balances.WCoinP + inFlightDelta.WCoinP),
                Math.Max(0, settled.Balances.GoblinPoints + inFlightDelta.GoblinPoints)).ApplyTo(account);
            Baselines[account.LoginName] = settled.Balances;
            return reconciled + settled.AppliedCount;
        }
        finally
        {
            syncLock.Release();
        }
    }

    /// <summary>
    /// Atomically writes and settles a keyed VIP daily grant (<c>vip-daily:{realm}:{canonicalId:N}:{hostDay}</c>)
    /// in the canonical shared store and updates the in-process coin sync baseline.
    /// </summary>
    /// <param name="store">The canonical shared store.</param>
    /// <param name="sharedPersistence">Optional fallback shared persistence provider.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="account">The local realm account entity.</param>
    /// <param name="hostDay">The host-zone day key.</param>
    /// <param name="coinType">The coin currency.</param>
    /// <param name="amount">The grant amount.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="grantedBy">The grant source.</param>
    /// <param name="reason">Serialized receipt metadata.</param>
    /// <param name="realm">Optional explicit realm identifier; defaults to <see cref="SharedCoinRealm.Current"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The outbox settlement outcome, or <c>null</c> if unavailable.</returns>
    public static async ValueTask<SharedDailyOutboxResult?> SettleDailyOutboxAsync(
        ISharedAccountStore? store,
        ISharedPersistenceContextProvider? sharedPersistence,
        GameConfiguration gameConfiguration,
        Account account,
        string hostDay,
        CashShopCoinType coinType,
        int amount,
        DateTime nowUtc,
        string? grantedBy,
        string? reason,
        string? realm = null,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(gameConfiguration);
        ArgumentNullException.ThrowIfNull(account);
        if (account.IsBot || account.IsTemplate || string.IsNullOrEmpty(account.LoginName))
        {
            return null;
        }

        var resolvedRealm = SharedCoinRealm.Resolve(realm);
        var syncLock = SyncLocks.GetOrAdd(account.LoginName, static _ => new SemaphoreSlim(1, 1));
        await syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var outcome = await ExecuteDailyOutboxLockedAsync(
                store,
                sharedPersistence,
                gameConfiguration,
                account.LoginName,
                hostDay,
                coinType,
                amount,
                nowUtc,
                grantedBy,
                reason,
                resolvedRealm,
                cancellationToken).ConfigureAwait(false);
            if (outcome is { IsReferenceApplied: true } settled)
            {
                Baselines[account.LoginName] = settled.Balances;
            }

            return outcome;
        }
        finally
        {
            syncLock.Release();
        }
    }

    /// <summary>
    /// Reconciles any locally pending VIP daily grants (<c>AppliedAt IS NULL</c>) into the canonical shared outbox,
    /// marking local rows settled only after canonical confirmation.
    /// </summary>
    /// <param name="store">The canonical shared store.</param>
    /// <param name="sharedPersistence">Optional fallback shared persistence provider.</param>
    /// <param name="gameConfiguration">The game configuration.</param>
    /// <param name="realmContext">The local realm player context.</param>
    /// <param name="realmAccount">The local realm account entity.</param>
    /// <param name="nowUtc">The current UTC instant.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <returns>The number of pending local daily grants settled and saved locally.</returns>
    public static async ValueTask<int> ReconcilePendingDailyGrantsAsync(
        ISharedAccountStore? store,
        ISharedPersistenceContextProvider? sharedPersistence,
        GameConfiguration gameConfiguration,
        IPlayerContext realmContext,
        Account realmAccount,
        DateTime nowUtc,
        CancellationToken cancellationToken = default)
    {
        if (realmAccount.IsBot || realmAccount.IsTemplate || string.IsNullOrEmpty(realmAccount.LoginName))
        {
            return 0;
        }

        var syncLock = SyncLocks.GetOrAdd(realmAccount.LoginName, static _ => new SemaphoreSlim(1, 1));
        await syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var pending = await realmContext.GetPendingCashShopCoinGrantsAsync(realmAccount.GetId(), cancellationToken).ConfigureAwait(false);
            var (appliedCount, settledAny, latestBalances) = await ReconcilePendingDailyGrantRowsLockedAsync(
                store,
                sharedPersistence,
                gameConfiguration,
                pending,
                realmAccount,
                nowUtc,
                cancellationToken).ConfigureAwait(false);
            if (settledAny && latestBalances is { } canonicalBalances)
            {
                canonicalBalances.ApplyTo(realmAccount);
                Baselines[realmAccount.LoginName] = canonicalBalances;
                await realmContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false);
            }

            return appliedCount;
        }
        finally
        {
            syncLock.Release();
        }
    }

    private static async ValueTask<(int AppliedCount, bool SettledAny, CoinBalances? LatestBalances)> ReconcilePendingDailyGrantRowsLockedAsync(
        ISharedAccountStore? store,
        ISharedPersistenceContextProvider? sharedPersistence,
        GameConfiguration gameConfiguration,
        IReadOnlyList<CashShopCoinGrant> pending,
        Account realmAccount,
        DateTime nowUtc,
        CancellationToken cancellationToken)
    {
        if (pending.Count == 0)
        {
            return (0, false, null);
        }

        var settledAny = false;
        var appliedCount = 0;
        CoinBalances? latestBalances = null;
        foreach (var row in pending)
        {
            if (row.AppliedAt is not null
                || row.AccountId != realmAccount.GetId()
                || row.Amount <= 0
                || !Enum.IsDefined(row.CoinType)
                || VipDailyCoins.ReadReceipt(row.Reason) is not { } proof
                || proof.AccountId != realmAccount.GetId()
                || row.Reference != $"vipdaily:{realmAccount.GetId():N}:{proof.SydneyDay}")
            {
                continue;
            }

            SharedDailyOutboxResult? outcome;
            try
            {
                outcome = await ExecuteDailyOutboxLockedAsync(
                    store,
                    sharedPersistence,
                    gameConfiguration,
                    realmAccount.LoginName,
                    proof.SydneyDay,
                    row.CoinType,
                    row.Amount,
                    nowUtc,
                    row.GrantedBy,
                    row.Reason,
                    proof.Realm ?? SharedCoinRealm.Current,
                    cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                continue;
            }

            if (outcome is { IsReferenceApplied: true } settled)
            {
                row.AppliedAt = nowUtc;
                settledAny = true;
                if (settled.WasInserted)
                {
                    appliedCount++;
                }

                latestBalances = settled.Balances;
            }
        }

        return (appliedCount, settledAny, latestBalances);
    }

    private static IPlayerContext? CreateSharedPlayerContext(
        ISharedAccountStore? store,
        ISharedPersistenceContextProvider? sharedPersistence,
        GameConfiguration gameConfiguration)
    {
        if (sharedPersistence is not null)
        {
            return sharedPersistence.CreateNewPlayerContext(gameConfiguration);
        }

        if (store is ISharedPersistenceContextProvider sharedProvider)
        {
            return sharedProvider.CreateNewPlayerContext(gameConfiguration);
        }

        if (store is IPersistenceContextProvider persistenceProvider)
        {
            return persistenceProvider.CreateNewPlayerContext(gameConfiguration);
        }

        return null;
    }

    private static async ValueTask<SharedDailyOutboxResult?> ExecuteDailyOutboxLockedAsync(
        ISharedAccountStore? store,
        ISharedPersistenceContextProvider? sharedPersistence,
        GameConfiguration gameConfiguration,
        string loginName,
        string hostDay,
        CashShopCoinType coinType,
        int amount,
        DateTime nowUtc,
        string? grantedBy,
        string? reason,
        string realm,
        CancellationToken cancellationToken)
    {
        if (store is not null)
        {
            var storeOutcome = await store.EnqueueAndApplyKeyedDailyGrantAsync(
                loginName,
                hostDay,
                coinType,
                amount,
                nowUtc,
                grantedBy,
                reason,
                realm,
                cancellationToken).ConfigureAwait(false);
            if (storeOutcome is not null)
            {
                return storeOutcome;
            }
        }

        using var sharedContext = CreateSharedPlayerContext(store, sharedPersistence, gameConfiguration);
        if (sharedContext is null)
        {
            return null;
        }

        return await SharedPersistenceResolver.EnqueueAndApplyKeyedDailyGrantInContextAsync(
            sharedContext,
            loginName,
            hostDay,
            coinType,
            amount,
            nowUtc,
            grantedBy,
            reason,
            realm,
            cancellationToken).ConfigureAwait(false);
    }

    /// <summary>
    /// Refreshes local account coin balances from canonical storage before computing a coordinated fee debit.
    /// </summary>
    /// <param name="store">The shared account store, or <c>null</c> on standalone realms.</param>
    /// <param name="account">The local realm account entity.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>A task.</returns>
    public static async ValueTask RefreshCanonicalCoinsAsync(
        ISharedAccountStore? store,
        Account? account,
        CancellationToken cancellationToken = default)
    {
        if (store is null || account is null || account.IsBot || account.IsTemplate || string.IsNullOrEmpty(account.LoginName))
        {
            return;
        }

        var syncLock = SyncLocks.GetOrAdd(account.LoginName, static _ => new SemaphoreSlim(1, 1));
        await syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (Baselines.TryGetValue(account.LoginName, out var known) && CoinBalances.Of(account) != known)
            {
                return;
            }

            if (await store.FindAsync(account.LoginName, cancellationToken).ConfigureAwait(false) is { } shared)
            {
                shared.Coins.ApplyTo(account);
                Baselines[account.LoginName] = shared.Coins;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Canonical availability will still fail closed during 2PC purchase prepare if unreachable.
        }
        finally
        {
            syncLock.Release();
        }
    }

    /// <summary>
    /// Persists a VIP purchase via <see cref="SharedCoinCoordinator"/> two-phase commit against
    /// <paramref name="store"/>, ensuring canonical shared <c>WCoin</c> debits and local VIP grants commit or
    /// refuse atomically.
    /// </summary>
    /// <param name="store">Coordinated canonical shared coin store.</param>
    /// <param name="localContext">Local realm persistence context containing the pending VIP grants.</param>
    /// <param name="createVerificationContext">Factory for recovery verification contexts.</param>
    /// <param name="account">The local account entity.</param>
    /// <param name="operationId">Caller-chosen stable operation identifier.</param>
    /// <param name="debitDelta">The negative canonical coin delta to debit.</param>
    /// <param name="source">Caller origin (<c>game</c> or <c>website</c>).</param>
    /// <param name="logger">Operational logger.</param>
    /// <param name="realmId">Optional explicit realm identifier; defaults to <see cref="SharedCoinRealm.Current"/>.</param>
    /// <param name="cancellationToken">Cancellation token.</param>
    /// <param name="player">Optional live player so post-commit uncertain outcomes disable saves cleanly.</param>
    /// <returns>The coordinated save outcome.</returns>
    public static async ValueTask<HNMO.GameLogic.PlugIns.Vip.VipSaveOutcome> SaveVipWithCoordinatedCoinsAsync(
        ICoordinatedSharedCoinStore store,
        IPlayerContext localContext,
        Func<IPlayerContext> createVerificationContext,
        Account account,
        Guid operationId,
        CoinBalances debitDelta,
        string source,
        ILogger logger,
        string? realmId = null,
        CancellationToken cancellationToken = default,
        Player? player = null)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(localContext);
        ArgumentNullException.ThrowIfNull(createVerificationContext);
        ArgumentNullException.ThrowIfNull(account);
        ArgumentNullException.ThrowIfNull(logger);

        if (player?.SavesDisabled == true || localContext is ISaveBlockingContext { SavesBlocked: true })
        {
            return HNMO.GameLogic.PlugIns.Vip.VipSaveOutcome.Pending;
        }

        var resolvedRealm = SharedCoinRealm.Resolve(realmId);
        if (debitDelta.IsZero || account.IsBot || account.IsTemplate || string.IsNullOrEmpty(account.LoginName))
        {
            return await localContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false)
                ? HNMO.GameLogic.PlugIns.Vip.VipSaveOutcome.Saved
                : HNMO.GameLogic.PlugIns.Vip.VipSaveOutcome.Pending;
        }

        var syncLock = SyncLocks.GetOrAdd(account.LoginName, static _ => new SemaphoreSlim(1, 1));
        await syncLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var payload = $"{resolvedRealm}|vip|{account.LoginName}|{operationId:N}|{debitDelta.WCoinC},{debitDelta.WCoinP},{debitDelta.GoblinPoints}";
            SharedCoinCommitResult result;
            try
            {
                result = await SharedCoinCoordinator.ExecuteAsync(
                    store,
                    localContext,
                    createVerificationContext,
                    account,
                    operationId,
                    debitDelta,
                    "vip-purchase",
                    source,
                    AssetOperationCommitter.PayloadHash(payload),
                    resolvedRealm,
                    logger,
                    cancellationToken: cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "VIP payment {OperationId} could not prepare canonical shared coin debit before local commit.", operationId);
                return HNMO.GameLogic.PlugIns.Vip.VipSaveOutcome.AbortedBeforeCommit;
            }

            switch (result.Outcome)
            {
                case SharedCoinCommitOutcome.Committed:
                case SharedCoinCommitOutcome.AlreadyCommitted:
                case SharedCoinCommitOutcome.CanonicalCommitDeferred:
                    Baselines[account.LoginName] = result.After;
                    return HNMO.GameLogic.PlugIns.Vip.VipSaveOutcome.Saved;
                case SharedCoinCommitOutcome.Uncertain:
                    player?.DisconnectWithoutSave(account.GetId(), operationId);
                    return HNMO.GameLogic.PlugIns.Vip.VipSaveOutcome.Pending;
                case SharedCoinCommitOutcome.Conflict:
                    return HNMO.GameLogic.PlugIns.Vip.VipSaveOutcome.Conflict;
                default:
                    return result.Gid is null
                        ? HNMO.GameLogic.PlugIns.Vip.VipSaveOutcome.RefusedInsufficientCoins
                        : HNMO.GameLogic.PlugIns.Vip.VipSaveOutcome.AbortedBeforeCommit;
            }
        }
        finally
        {
            syncLock.Release();
        }
    }
}

/// <summary>What one <see cref="SeasonSharedAccounts.TrySyncCoinsAsync"/> did, to take it back if the caller's save fails.</summary>
/// <param name="LoginName">The login name.</param>
/// <param name="Delta">The change the shared store really applied (less than asked when a balance was kept at zero).</param>
/// <param name="PreviousBaseline">The baseline before the sync.</param>
/// <param name="Shift">What the account took over from the shared balances (shared balance after the change minus the account's own balance).</param>
public readonly record struct CoinSyncReceipt(string LoginName, CoinBalances Delta, CoinBalances PreviousBaseline, CoinBalances Shift);
