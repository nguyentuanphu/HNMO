// <copyright file="SeasonSharedAccounts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence;
using Microsoft.Extensions.Logging;

/// <summary>Synchronizes shared account balances and pending grants between a realm and its configured <see cref="ISharedAccountStore"/>.</summary>
public static class SeasonSharedAccounts
{
    /// <summary>Sends the change of the coins to a store which can't prepare changes.</summary>
    /// <param name="store">The store.</param>
    /// <param name="account">The account.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>What was done; <c>null</c> if it wasn't possible.</returns>
    public static async ValueTask<CoinSyncReceipt?> TrySyncCoinsAsync(ISharedAccountStore? store, Account? account, CancellationToken cancellationToken = default)
    {
        if (store is null || account is null || string.IsNullOrWhiteSpace(account.LoginName))
        {
            return null;
        }

        var previousBaseline = SharedCoinCoordinator.EnsureBaseline(account);
        var current = CoinBalances.Of(account);
        var delta = current - previousBaseline;

        try
        {
            if (delta.IsZero)
            {
                return await store.FindAsync(account.LoginName, cancellationToken).ConfigureAwait(false) is not null
                    ? new CoinSyncReceipt(account.LoginName, default, previousBaseline, default)
                    : null;
            }

            if (await store.AddCoinsAndReportAsync(account.LoginName, delta, cancellationToken).ConfigureAwait(false) is not var (before, after))
            {
                return null;
            }

            var appliedDelta = after - before;
            var shift = after - current;
            if (!shift.IsZero)
            {
                after.ApplyTo(account);
            }

            SharedCoinCoordinator.SetBaseline(account, after);
            return new CoinSyncReceipt(account.LoginName, appliedDelta, previousBaseline, shift);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Fail closed when the shared store is unreachable or throws.
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>Takes that back, because the own save has failed.</summary>
    /// <param name="store">The store.</param>
    /// <param name="account">The account.</param>
    /// <param name="receipt">What was done.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    public static async ValueTask UndoCoinSyncAsync(ISharedAccountStore store, Account account, CoinSyncReceipt receipt, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(account);

        if (!receipt.Delta.IsZero)
        {
            var undoDelta = new CoinBalances(-receipt.Delta.WCoinC, -receipt.Delta.WCoinP, -receipt.Delta.GoblinPoints);
            await store.AddCoinsAsync(receipt.LoginName, undoDelta, cancellationToken).ConfigureAwait(false);
        }

        if (!receipt.Shift.IsZero)
        {
            (CoinBalances.Of(account) - receipt.Shift).ApplyTo(account);
        }

        SharedCoinCoordinator.SetBaseline(account, receipt.PreviousBaseline);
    }

    /// <summary>Applies the waiting grants of the shared store.</summary>
    /// <param name="store">The store.</param>
    /// <param name="player">The player.</param>
    /// <param name="nowUtc">The time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>Their number.</returns>
    public static async ValueTask<int> ApplyPendingGrantsAsync(ISharedAccountStore? store, Player player, DateTime nowUtc, CancellationToken cancellationToken = default)
    {
        if (store is null || player?.Account is not { LoginName.Length: > 0 } account)
        {
            return 0;
        }

        if (await store.FindAsync(account.LoginName, cancellationToken).ConfigureAwait(false) is null)
        {
            var snapshot = new SharedAccount(
                account.LoginName,
                account.PasswordHash ?? string.Empty,
                account.SecurityCode ?? string.Empty,
                account.EMail ?? string.Empty,
                account.State,
                account.LanguageIsoCode,
                account.ChatBanUntil,
                CoinBalances.Of(account));
            await store.EnsureAccountAsync(snapshot, cancellationToken).ConfigureAwait(false);
            SharedCoinCoordinator.SetBaseline(account, snapshot.Coins);
        }

        if (await store.ApplyPendingGrantsAsync(account.LoginName, nowUtc, cancellationToken).ConfigureAwait(false) is not { } applied)
        {
            return 0;
        }

        if (applied.AppliedCount > 0)
        {
            applied.Balances.ApplyTo(account);
            SharedCoinCoordinator.SetBaseline(account, applied.Balances);
        }

        return applied.AppliedCount;
    }

    /// <summary>
    /// Mirrors an account from the shared account store into the realm's local database before login.
    /// Returns <c>(null, false)</c> when the account does not exist in the shared store,
    /// <c>(null, true)</c> when the shared store or local save fails, or <c>(snapshot, false)</c> on success.
    /// </summary>
    /// <param name="player">The connecting player.</param>
    /// <param name="store">The shared account store.</param>
    /// <param name="loginName">The login name being authenticated.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The mirrored snapshot and whether an error occurred.</returns>
    public static async ValueTask<(SharedAccount? Account, bool Failed)> MirrorAccountOnLoginAsync(
        Player player,
        ISharedAccountStore store,
        string loginName,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(player);
        ArgumentNullException.ThrowIfNull(store);

        if (string.IsNullOrWhiteSpace(loginName))
        {
            return (null, false);
        }

        SharedAccount? shared;
        try
        {
            shared = await store.FindAsync(loginName, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Fail closed when the shared account store is unreachable or throws.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogError(ex, "Shared account lookup failed during login for {LoginName}.", loginName);
            return (null, true);
        }

        if (shared is null)
        {
            return (null, false);
        }

        try
        {
            var local = await player.PersistenceContext.GetAccountByLoginNameAsync(shared.LoginName, cancellationToken).ConfigureAwait(false);
            var isNew = local is null;
            if (local is null)
            {
                local = player.PersistenceContext.CreateNew<Account>();
                local.LoginName = shared.LoginName;
                local.RegistrationDate = player.GameContext.Clock.UtcNow;
            }

            var changed = isNew;
            changed |= SetIfChanged(local.PasswordHash, shared.PasswordHash ?? string.Empty, value => local.PasswordHash = value);
            changed |= SetIfChanged(local.SecurityCode, shared.SecurityCode ?? string.Empty, value => local.SecurityCode = value);
            changed |= SetIfChanged(local.EMail, shared.EMail ?? string.Empty, value => local.EMail = value);
            if (local.State != shared.State)
            {
                local.State = shared.State;
                changed = true;
            }

            var language = string.IsNullOrWhiteSpace(shared.LanguageIsoCode)
                ? (string.IsNullOrWhiteSpace(local.LanguageIsoCode) ? "en" : local.LanguageIsoCode)
                : shared.LanguageIsoCode;
            changed |= SetIfChanged(local.LanguageIsoCode, language, value => local.LanguageIsoCode = value);
            if (local.ChatBanUntil != shared.ChatBanUntil)
            {
                local.ChatBanUntil = shared.ChatBanUntil;
                changed = true;
            }

            if (CoinBalances.Of(local) != shared.Coins)
            {
                shared.Coins.ApplyTo(local);
                changed = true;
            }

            if (changed)
            {
                if (!await player.PersistenceContext.SaveChangesAsync(cancellationToken).ConfigureAwait(false))
                {
                    player.Logger.LogError("Failed to persist mirrored shared account {LoginName}.", shared.LoginName);
                    return (null, true);
                }

                player.RenewPersistenceContext();
            }
            else
            {
                SharedCoinCoordinator.SetBaseline(local, shared.Coins);
            }

            return (shared, false);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // Fail closed when the realm mirror write fails.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            player.Logger.LogError(ex, "Failed to mirror shared account {LoginName} into the realm database.", shared.LoginName);
            return (null, true);
        }
    }

    /// <summary>Saves a player together with the change of its shared coins.</summary>
    /// <param name="store">The store.</param>
    /// <param name="player">The player.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c> if nothing was saved, or if nobody knows it. Then the saves of the player are blocked.</returns>
    internal static async ValueTask<bool> SaveWithCoordinatedCoinsAsync(ICoordinatedSharedCoinStore store, Player player, CancellationToken cancellationToken = default)
        => (await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, player, cancellationToken).ConfigureAwait(false)).IsSaved;

    private static bool SetIfChanged(string current, string next, Action<string> assign)
    {
        if (string.Equals(current, next, StringComparison.Ordinal))
        {
            return false;
        }

        assign(next);
        return true;
    }
}
