// <copyright file="ISharedAccountStore.cs" company="HNMO">
// Licensed under the MIT License. See LICENSE file in the project root for full license information.
// </copyright>

namespace HNMO.Persistence;

using System.Threading;
using HNMO.DataModel.Configuration;
using HNMO.DataModel.Entities;

/// <summary>The accounts and coins which belong to Season 6, and which the other realms use, too.</summary>
/// <remarks>HNMO has its own file for this. It stands in for it, so that the project can be built and tested alone.</remarks>
public interface ISharedAccountStore
{
    /// <summary>Gets a value indicating whether logins must authenticate against and mirror from this store.</summary>
    bool IsAuthoritativeForLogin => true;

    /// <summary>Finds an account.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The account; <c>null</c> if there is none.</returns>
    ValueTask<SharedAccount?> FindAsync(string loginName, CancellationToken cancellationToken = default);

    /// <summary>Changes the coins in one step. There are never less than none.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="change">The change.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The new balances; <c>null</c> without an account.</returns>
    ValueTask<CoinBalances?> AddCoinsAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default);

    /// <summary>Changes the coins in one step, and tells what they were before.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="change">The change.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The balances; <c>null</c> without an account.</returns>
    async ValueTask<(CoinBalances Before, CoinBalances After)?> AddCoinsAndReportAsync(string loginName, CoinBalances change, CancellationToken cancellationToken = default)
        => await this.FindAsync(loginName, cancellationToken).ConfigureAwait(false) is { } account
            && await this.AddCoinsAsync(loginName, change, cancellationToken).ConfigureAwait(false) is { } after
                ? (account.Coins, after)
                : null;

    /// <summary>Applies all waiting grants.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="nowUtc">The time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result; <c>null</c> if that's not possible.</returns>
    ValueTask<SharedCoinGrantApplyResult?> ApplyPendingGrantsAsync(string loginName, DateTime nowUtc, CancellationToken cancellationToken = default) => new((SharedCoinGrantApplyResult?)null);

    /// <summary>Changes the state of an account.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="state">The state.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>false</c> if that's not possible.</returns>
    ValueTask<bool> SetAccountStateAsync(string loginName, AccountState state, CancellationToken cancellationToken = default) => new(false);

    /// <summary>Mirrors a local account snapshot into the shared store when it does not already exist.</summary>
    /// <param name="account">The account snapshot to insert if absent.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if inserted or already present; <c>false</c> if not supported.</returns>
    ValueTask<bool> EnsureAccountAsync(SharedAccount account, CancellationToken cancellationToken = default) => new(false);

    /// <summary>Gives coins which are given once a day and realm.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="hostDay">The day of the host.</param>
    /// <param name="coinType">The type of the coins.</param>
    /// <param name="amount">The number.</param>
    /// <param name="nowUtc">The time.</param>
    /// <param name="grantedBy">Who gives them.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="realm">The realm, if it's not this one.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result; <c>null</c> if that's not possible.</returns>
    ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyKeyedDailyGrantAsync(string loginName, string hostDay, CashShopCoinType coinType, int amount, DateTime nowUtc, string? grantedBy, string? reason, string? realm = null, CancellationToken cancellationToken = default) => new((SharedDailyOutboxResult?)null);

    /// <summary>Gives coins which are given once per account across all seasons for the specified key.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="hostKey">The account-wide idempotency key (for example, a date or event key).</param>
    /// <param name="coinType">The type of the coins.</param>
    /// <param name="amount">The number.</param>
    /// <param name="nowUtc">The time.</param>
    /// <param name="grantedBy">Who gives them.</param>
    /// <param name="reason">The reason.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The result; <c>null</c> if that's not possible.</returns>
    ValueTask<SharedDailyOutboxResult?> EnqueueAndApplyAccountGrantAsync(string loginName, string hostKey, CashShopCoinType coinType, int amount, DateTime nowUtc, string? grantedBy, string? reason, CancellationToken cancellationToken = default) => new((SharedDailyOutboxResult?)null);

    /// <summary>Attempts to register an exclusive cross-season session for an account.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="season">The season/realm identifier.</param>
    /// <param name="serverId">The game server identifier.</param>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The acquisition outcome, including any existing session blocking login.</returns>
    ValueTask<CrossSeasonSessionResult> TryAcquireCrossSeasonSessionAsync(string loginName, string season, int serverId, DateTime nowUtc, CancellationToken cancellationToken = default)
        => new(new CrossSeasonSessionResult(true, null));

    /// <summary>Releases a previously acquired cross-season session if owned by the specified season and server.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="season">The season/realm identifier.</param>
    /// <param name="serverId">The game server identifier.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask ReleaseCrossSeasonSessionAsync(string loginName, string season, int serverId, CancellationToken cancellationToken = default)
        => default;

    /// <summary>Renews the heartbeat timestamp of an active cross-season session owned by the specified season and server.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="season">The season/realm identifier.</param>
    /// <param name="serverId">The game server identifier.</param>
    /// <param name="nowUtc">The current UTC time.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The task.</returns>
    ValueTask RenewCrossSeasonSessionAsync(string loginName, string season, int serverId, DateTime nowUtc, CancellationToken cancellationToken = default)
        => default;

    /// <summary>Removes expired cross-season session marks left behind by stopped or crashed servers.</summary>
    /// <param name="staleBeforeUtc">Marks with <c>UpdatedUtc</c> at or before this timestamp are removed.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The number of expired marks removed.</returns>
    ValueTask<int> CleanupExpiredCrossSeasonSessionsAsync(DateTime staleBeforeUtc, CancellationToken cancellationToken = default)
        => new(0);

    /// <summary>Checks whether the account currently has any open (unsettled) prepared shared-coin transaction across any realm.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns><c>true</c> if an unsettled prepared transaction exists for the account; otherwise <c>false</c>.</returns>
    ValueTask<bool> HasPendingPreparedTransactionAsync(string loginName, CancellationToken cancellationToken = default)
        => new(false);

    /// <summary>Gets the oldest creation timestamp (UTC) of an open prepared shared-coin transaction for the account, if any.</summary>
    /// <param name="loginName">The login name.</param>
    /// <param name="cancellationToken">The cancellation token.</param>
    /// <returns>The oldest open prepared transaction timestamp in UTC; otherwise <c>null</c>.</returns>
    ValueTask<DateTime?> GetOldestPendingPreparedTransactionUtcAsync(string loginName, CancellationToken cancellationToken = default)
        => new((DateTime?)null);
}
