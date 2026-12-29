// <copyright file="SeasonSharedAccounts.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.GameLogic.Seasons;

using System.Threading;
using HNMO.DataModel.Entities;
using HNMO.Persistence;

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

    /// <summary>Saves a player together with the change of its shared coins.</summary>
    /// <param name="store">The store.</param>
    /// <param name="player">The player.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c> if nothing was saved, or if nobody knows it. Then the saves of the player are blocked.</returns>
    internal static async ValueTask<bool> SaveWithCoordinatedCoinsAsync(ICoordinatedSharedCoinStore store, Player player, CancellationToken cancellationToken = default)
        => (await SharedCoinCoordinator.SaveWithCoordinatedCoinsAsync(store, player, cancellationToken).ConfigureAwait(false)).IsSaved;
}
